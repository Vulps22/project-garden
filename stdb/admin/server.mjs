import { createServer } from 'node:http';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { readFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { extname, join, normalize } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = fileURLToPath(new URL('.', import.meta.url));
const port = Number(process.env.PORT ?? 4477);
const cli = readFileSync(join(homedir(), '.config/spacetime/cli.toml'), 'utf8');
const token = process.env.STDB_TOKEN ?? cli.match(/spacetimedb_token\s*=\s*"([^"]+)"/)?.[1];
const host = process.env.STDB_HOST ?? 'https://maincloud.spacetimedb.com';
const database = process.env.STDB_DB ?? JSON.parse(readFileSync(join(here, '../spacetime.local.json'), 'utf8')).database;
if (!token) throw new Error('no SpacetimeDB token: log in with `spacetime login` or set STDB_TOKEN');

const base = `${host}/v1/database/${encodeURIComponent(database)}`;
const auth = { Authorization: `Bearer ${token}` };
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml' };
const localHosts = new Set([`127.0.0.1:${port}`, `localhost:${port}`]);

async function body(req) {
  const parts = [];
  for await (const part of req) parts.push(part);
  return Buffer.concat(parts).toString('utf8');
}

function send(res, status, text, type = 'application/json') {
  res.writeHead(status, { 'Content-Type': type, 'Cache-Control': 'no-store' });
  res.end(text);
}

async function relay(res, response) {
  send(res, response.status, await response.text(), response.headers.get('content-type') ?? 'text/plain');
}

const PLAYER_TABLES = ['plant_slot', 'plot_access', 'plot', 'warehouse', 'almanac_entry', 'keys', 'thatch_log', 'login', 'player'];

async function query(sql) {
  const response = await fetch(`${base}/sql`, { method: 'POST', headers: auth, body: sql });
  if (!response.ok) throw new Error(`${sql}: ${await response.text()}`);
  return (await response.json())[0];
}

async function resetPlayers() {
  const online = (await query("SELECT * FROM login WHERE room != ''")).rows.length;
  if (online) throw new Error(`${online} connection(s) in a room; reset when nobody is in the world`);
  const backup = {};
  for (const table of PLAYER_TABLES) backup[table] = await query(`SELECT * FROM ${table}`);
  await mkdir(join(here, 'backups'), { recursive: true });
  const file = join(here, 'backups', `${database}-${new Date().toISOString().replace(/[:.]/g, '-')}.json`);
  await writeFile(file, JSON.stringify(backup));
  const deleted = {};
  for (const table of PLAYER_TABLES) deleted[table] = (await query(`DELETE FROM ${table}`)).stats.rows_deleted;
  console.log(`reset ${database}: ${JSON.stringify(deleted)}, backup ${file}`);
  return { deleted, backup: file };
}

async function api(req, res, path) {
  if (req.headers['x-garden-admin'] !== '1') return send(res, 403, 'missing X-Garden-Admin header', 'text/plain');
  if (path === '/api/info' && req.method === 'GET') return send(res, 200, JSON.stringify({ host, database }));
  if (path === '/api/sql' && req.method === 'POST') {
    const sql = (await body(req)).trim();
    if (!/^select\s/i.test(sql) || sql.includes(';')) return send(res, 400, 'only one SELECT at a time; changes go through the Admin reducers', 'text/plain');
    return relay(res, await fetch(`${base}/sql`, { method: 'POST', headers: auth, body: sql }));
  }
  const call = path.match(/^\/api\/call\/(Admin[A-Za-z]+)$/);
  if (call && req.method === 'POST') {
    const reducer = call[1].replace(/[A-Z]/g, (c, i) => (i ? '_' : '') + c.toLowerCase());
    return relay(res, await fetch(`${base}/call/${reducer}`, { method: 'POST', headers: { ...auth, 'Content-Type': 'application/json' }, body: await body(req) }));
  }
  if (path === '/api/reset' && req.method === 'POST') {
    if ((await body(req)).trim() !== database) return send(res, 400, 'type the database name to confirm', 'text/plain');
    return send(res, 200, JSON.stringify(await resetPlayers()));
  }
  if (path === '/api/schema' && req.method === 'GET') return relay(res, await fetch(`${base}/schema?version=9`, { headers: auth }));
  if (path === '/api/logs' && req.method === 'GET') {
    const lines = Math.min(Number(new URL(req.url, 'http://x').searchParams.get('lines')) || 500, 5000);
    return relay(res, await fetch(`${base}/logs?num_lines=${lines}`, { headers: auth }));
  }
  send(res, 404, 'no such endpoint', 'text/plain');
}

createServer(async (req, res) => {
  try {
    if (!localHosts.has(req.headers.host ?? '')) return send(res, 421, 'local only', 'text/plain');
    const path = new URL(req.url, 'http://x').pathname;
    if (path.startsWith('/api/')) return await api(req, res, path);
    const file = normalize(join(here, 'public', path === '/' ? 'index.html' : path));
    if (!file.startsWith(join(here, 'public'))) return send(res, 404, 'not found', 'text/plain');
    send(res, 200, await readFile(file), types[extname(file)] ?? 'application/octet-stream');
  } catch (error) {
    send(res, error.code === 'ENOENT' ? 404 : 502, String(error.message ?? error), 'text/plain');
  }
}).listen(port, '127.0.0.1', () => console.log(`Garden admin for ${database} on ${host}: http://localhost:${port}`));
