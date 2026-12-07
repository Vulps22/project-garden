export const esc = value => String(value ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const players = new Map();
const crops = new Map();
const islands = new Map();
const identities = new Map();
const instances = new Set();

const hex = id => String(id).toLowerCase().replace(/^0x/, '');

export function learn(db) {
  players.clear(); crops.clear(); islands.clear(); identities.clear(); instances.clear();
  for (const p of db.player) players.set(p.somnium_id, p.name || 'Unnamed player');
  for (const s of db.seed) {
    crops.set(s.id, `${s.display_name || s.id} seed`);
    crops.set(s.plant_id, s.display_name || s.plant_id);
  }
  for (const c of db.crop) crops.set(c.id, c.display_name || c.id);
  for (const i of db.item) crops.set(i.id, i.display_name || i.id);
  for (const i of db.island) islands.set(String(i.island_id), i.name || `${i.category || 'Island'} #${i.island_id}`);
  for (const l of db.login) identities.set(hex(l.identity), l.somnium_id);
  for (const i of db.instance) instances.add(i.instance_id);
  for (const l of db.login) if (l.room) instances.add(instanceOf(l.room));
}

export const instanceOf = room => {
  const parts = String(room ?? '').split(':');
  return parts.length === 3 ? parts[1] : String(room ?? '');
};

export function instanceLabel(id) {
  const world = /^default_custom_(\d+)_/.exec(id);
  if (world) return `Default room · world ${world[1]}`;
  if (GUID.test(id)) return `Room ${id.slice(0, 4).toUpperCase()}`;
  return id.length > 24 ? `Room ${id.slice(0, 8)}…` : id;
}

export const playerName = id => players.get(id);
export const cropName = id => crops.get(id);
export const playerOfIdentity = identity => identities.get(hex(identity));
export const initial = name => [...String(name || '?').trim()][0]?.toUpperCase() ?? '?';

export function hue(text) {
  let h = 0;
  for (const c of String(text)) h = (h * 31 + c.charCodeAt(0)) % 360;
  return `hsl(${h} 55% 65%)`;
}

function chip(kind, id, label, known = true, mark = '') {
  return `<button class="ref k-${kind}${known ? '' : ' unknown'}" data-ref="${kind}" data-id="${esc(id)}" title="${esc(id)}"><span class="dot">${esc(mark)}</span><span class="label">${esc(label)}</span><span class="raw">${esc(id)}</span></button>`;
}

export function ref(kind, id) {
  if (id === '' || id == null) return '<span class="when">—</span>';
  const key = String(id);
  switch (kind) {
    case 'player': return chip('player', key, players.get(key) ?? `Unknown ${key.slice(0, 8)}`, players.has(key), initial(players.get(key)));
    case 'crop': return chip('crop', key, crops.get(key) ?? key, crops.has(key), '✿');
    case 'item': return chip('crop', key, crops.get(key) ?? key, crops.has(key), '✿');
    case 'island': return chip('island', key, islands.get(key) ?? `Island #${key}`, islands.has(key), '◆');
    case 'instance': return chip('instance', key, instanceLabel(key), instances.has(key), '⌂');
    case 'room': return ref('instance', instanceOf(key));
    case 'identity': {
      const player = identities.get(hex(key));
      return player ? chip('player', player, `${players.get(player) ?? player} (device)`, true, initial(players.get(player))) : chip('identity', key, `${hex(key).slice(0, 10)}…`, false, '#');
    }
    case 'composite': return key.includes('|') ? key.split('|').map(part => guess(part) ?? `<span class="mono">${esc(part)}</span>`).join(' <span class="when">·</span> ') : guess(key) ?? esc(key);
    default: return guess(key) ?? esc(key);
  }
}

export function guess(text) {
  const key = String(text);
  if (players.has(key)) return ref('player', key);
  if (crops.has(key)) return ref('crop', key);
  if (identities.has(hex(key)) && /^(0x)?[0-9a-f]{64}$/i.test(key)) return ref('identity', key);
  if (instances.has(key) || /^default_custom_\d+_/.test(key)) return ref('instance', key);
  if (key.split(':').length === 3 && instances.has(instanceOf(key))) return ref('room', key);
  if (/^seed\.[a-z0-9_]+$/.test(key)) return ref('item', key);
  return null;
}

const columnKinds = {
  somnium_id: 'player', owner_somnium_id: 'player', planter_somnium_id: 'player', uploader: 'player',
  seed_id: 'item', plant_id: 'item', item_id: 'item', island_id: 'island', instance_id: 'instance', sent_to: 'instance',
  room: 'room', identity: 'identity', key: 'composite', plot_key: 'composite',
};

export function cell(column, value) {
  if (value instanceof Date) return when(value);
  if (value && typeof value === 'object') {
    if ('durationMs' in value) return `${(value.durationMs / 1000).toLocaleString()} s`;
    const [variant, inner] = Object.entries(value)[0] ?? [];
    if (inner instanceof Date) return `${esc(variant)} ${when(inner)}`;
    if (inner && typeof inner === 'object' && 'durationMs' in inner) return `${esc(variant)} every ${(inner.durationMs / 1000).toLocaleString()} s`;
    return `<span class="mono">${esc(JSON.stringify(value))}</span>`;
  }
  if (typeof value === 'boolean') return value ? '<span class="pill ok">yes</span>' : '<span class="pill">no</span>';
  if (/_ms$/.test(column) && typeof value === 'number' && value > 1e12) return when(new Date(value));
  if (columnKinds[column]) return ref(columnKinds[column], value);
  if (typeof value === 'number') return value.toLocaleString();
  const text = String(value ?? '');
  if (text.length > 80) return `<span class="mono" title="${esc(text.slice(0, 2000))}">${esc(text.slice(0, 80))}…</span>`;
  return guess(text) ?? esc(text);
}

export function when(date) {
  if (!(date instanceof Date) || Number.isNaN(+date)) return '—';
  const seconds = (Date.now() - date) / 1000;
  const abs = Math.abs(seconds);
  const [n, unit] = abs < 60 ? [abs, 's'] : abs < 3600 ? [abs / 60, 'm'] : abs < 86400 ? [abs / 3600, 'h'] : [abs / 86400, 'd'];
  const text = `${Math.floor(n)}${unit}`;
  return `<span class="when" title="${date.toLocaleString()}">${seconds >= 0 ? `${text} ago` : `in ${text}`}</span>`;
}

const tokens = /([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})|(default_custom_\d+_[0-9A-F]{16,})|((?:0x)?[0-9a-f]{64})|(seed\.[a-z0-9_]+)|(island (\d+))/gi;

export function linkify(text) {
  let out = '';
  let last = 0;
  for (const m of String(text).matchAll(tokens)) {
    out += esc(text.slice(last, m.index));
    if (m[6]) out += `island ${ref('island', m[6])}`;
    else if (m[4]) out += ref('item', m[4]);
    else if (m[3]) out += identities.has(hex(m[3])) ? ref('identity', m[3]) : `<span class="mono">${esc(m[3].slice(0, 12))}…</span>`;
    else out += guess(m[0]) ?? (m[2] ? ref('instance', m[0]) : chip('instance', m[0], instanceLabel(m[0]), false, '⌂'));
    last = m.index + m[0].length;
  }
  return out + esc(String(text).slice(last));
}
