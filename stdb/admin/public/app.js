import { call, info, loadAll, logs, schema, sql } from './api.js';
import { cell, cropName, esc, hue, initial, instanceLabel, instanceOf, learn, linkify, playerName, ref, when } from './names.js';

const main = document.getElementById('main');
const DAY = 86400000;
let db = null;
let loadedAt = null;
const ui = { sort: {}, filters: {}, logs: { level: 'all', text: '', lines: 500, follow: false, rows: [] }, table: null, sqlResult: null };
let followTimer = null;
let adminReady = true;

function toast(text, bad = false) {
  const el = document.createElement('div');
  el.className = `toast${bad ? ' bad' : ''}`;
  el.textContent = text;
  document.getElementById('toasts').append(el);
  setTimeout(() => el.remove(), bad ? 8000 : 3500);
}

async function reload() {
  db = await loadAll();
  learn(db);
  loadedAt = new Date();
  document.getElementById('stamp').textContent = `Loaded ${loadedAt.toLocaleTimeString()}`;
}

async function act(reducer, args, done) {
  document.querySelectorAll('button').forEach(b => { b.disabled = true; });
  try {
    await call(reducer, args);
    await reload();
    toast(done);
  } catch (error) {
    toast(`${reducer} failed: ${error.message}`, true);
  }
  render();
}

const sum = (rows, f) => rows.reduce((a, r) => a + Number(f(r) || 0), 0);
const count = (rows, f) => rows.reduce((m, r) => m.set(f(r), (m.get(f(r)) ?? 0) + 1), new Map());
const amount = n => `<span class="amt ${n > 0 ? 'pos' : n < 0 ? 'neg' : ''}">${n > 0 ? '+' : ''}${Number(n).toLocaleString()}</span>`;
const thatch = n => `<span class="thatch">${Number(n).toLocaleString()}</span>`;
const online = () => db.login.filter(l => l.room);
const onlineIds = () => new Set(online().map(l => l.somnium_id));
const keysOf = id => db.keys.filter(k => k.somnium_id === id).map(k => k.key);

function table(id, rows, columns, { onRow, empty = 'Nothing here yet.', limit = 1000 } = {}) {
  const state = ui.sort[id];
  if (state) {
    const column = columns[state.i];
    const value = column.sort ?? (r => r[column.key]);
    rows = [...rows].sort((a, b) => {
      const x = value(a); const y = value(b);
      const order = x instanceof Date || typeof x === 'number' ? x - y : String(x ?? '').localeCompare(String(y ?? ''));
      return state.asc ? order : -order;
    });
  }
  const head = columns.map((c, i) => `<th class="${c.num ? 'num' : ''}${state?.i === i ? ` sorted${state.asc ? ' asc' : ''}` : ''}" data-sort="${id}:${i}">${esc(c.label)}</th>`).join('');
  const body = rows.slice(0, limit).map(r => `<tr${onRow ? ` class="click" data-go="${esc(onRow(r))}"` : ''}>${columns.map(c => `<td class="${c.num ? 'num' : ''}${c.long ? ' long' : ''}">${c.render ? c.render(r) : cell(c.key, r[c.key])}</td>`).join('')}</tr>`).join('');
  const more = rows.length > limit ? `<div class="empty">Showing ${limit} of ${rows.length}</div>` : '';
  return `<div class="table-wrap"><table><thead><tr>${head}</tr></thead><tbody>${body}</tbody></table>${rows.length ? more : `<div class="empty">${empty}</div>`}</div>`;
}

const stat = (label, value, hint = '') => `<div class="stat"><span>${esc(label)}</span><b>${value}</b><i>${hint}</i></div>`;

function barList(entries, render, color = 'var(--green)') {
  const max = Math.max(1, ...entries.map(e => e[1]));
  return `<div class="bar-list">${entries.map(([key, value]) => `<div class="bl"><div>${render(key)}</div><div class="track"><div class="fill" style="width:${(value / max) * 100}%;background:${color}"></div></div><div class="num">${value.toLocaleString()}</div></div>`).join('') || '<div class="empty">No data</div>'}</div>`;
}

function dailyChart(rows, days = 30) {
  const start = new Date(Date.now() - (days - 1) * DAY).setHours(0, 0, 0, 0);
  const buckets = Array.from({ length: days }, (_, i) => ({ day: new Date(start + i * DAY), earned: 0, spent: 0, admin: 0 }));
  for (const r of rows) {
    const i = Math.floor((r.created_at - start) / DAY);
    if (i < 0 || i >= days) continue;
    if (r.reason === 'admin') buckets[i].admin += Math.abs(r.amount);
    else if (r.amount > 0) buckets[i].earned += r.amount;
    else buckets[i].spent -= r.amount;
  }
  const max = Math.max(1, ...buckets.map(b => Math.max(b.earned, b.spent + b.admin)));
  const w = 900; const h = 180; const pad = 18; const bw = (w - 30) / days;
  const top = 12;
  const y = v => top + (h - pad - top) * (1 - v / max);
  const bars = buckets.map((b, i) => {
    const x = 30 + i * bw;
    const label = `${b.day.toLocaleDateString()} — earned ${b.earned}, spent ${b.spent}, admin ${b.admin}`;
    return `<g><title>${label}</title>
      <rect x="${x + 1}" y="${y(b.earned)}" width="${bw / 2 - 1}" height="${h - pad - y(b.earned)}" rx="2" fill="var(--green)"/>
      <rect x="${x + bw / 2}" y="${y(b.spent)}" width="${bw / 2 - 1}" height="${h - pad - y(b.spent)}" rx="2" fill="var(--thatch)"/>
      ${b.admin ? `<rect x="${x + bw / 2}" y="${y(b.spent + b.admin)}" width="${bw / 2 - 1}" height="${y(b.spent) - y(b.spent + b.admin)}" rx="2" fill="var(--violet)"/>` : ''}
      ${i % 5 === 0 ? `<text x="${x}" y="${h - 4}">${b.day.getDate()}/${b.day.getMonth() + 1}</text>` : ''}</g>`;
  }).join('');
  const grid = [0.5, 1].map(f => `<line x1="30" x2="${w}" y1="${y(max * f)}" y2="${y(max * f)}" stroke="var(--line)"/><text x="0" y="${y(max * f) + 3}">${Math.round(max * f)}</text>`).join('');
  return `<svg class="chart" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none">${grid}${bars}</svg>
    <div class="legend"><span><i style="background:var(--green)"></i>Earned (sales)</span><span><i style="background:var(--thatch)"></i>Spent (seeds)</span><span><i style="background:var(--violet)"></i>Admin</span></div>`;
}

function overview() {
  const log = db.thatch_log;
  const now = Date.now();
  const recent = log.filter(r => now - r.created_at < DAY);
  const newPlayers = db.player.filter(p => now - p.created_at < 7 * DAY).length;
  const reported = db.island.filter(i => i.reported && !i.deleted_at_ms);
  const published = db.island.filter(i => i.published_at_ms && !i.deleted_at_ms).length;
  const buys = [...count(log.filter(r => r.reason === 'buy'), r => r.item_id)].sort((a, b) => b[1] - a[1]).slice(0, 8);
  const sales = new Map();
  for (const r of log.filter(r => r.reason === 'sell')) sales.set(r.item_id, (sales.get(r.item_id) ?? 0) + r.amount);
  const rich = db.player.map(p => [p.somnium_id, p.thatch]).sort((a, b) => b[1] - a[1]).slice(0, 8);
  const latest = [...log].sort((a, b) => b.created_at - a.created_at).slice(0, 10);
  return `
    <div class="head"><h1>Overview</h1><span class="grow"></span><span class="sub">${db.player.length} players · ${log.length} Thatch changes in the last 30 days</span></div>
    ${reported.length ? `<div class="card" style="border-color:var(--red)"><b style="color:var(--red)">${reported.length} reported island${reported.length > 1 ? 's' : ''}</b> waiting: ${reported.map(i => ref('island', i.island_id)).join(' ')} <a href="#/islands">Review</a></div>` : ''}
    <div class="stats">
      ${stat('Players', db.player.length.toLocaleString(), `+${newPlayers} this week`)}
      ${stat('Online now', onlineIds().size, `${online().length} connections`)}
      ${stat('Open rooms', db.instance.length, `${db.plot.length} plots claimed`)}
      ${stat('Thatch held', thatch(sum(db.player, p => p.thatch)), `avg ${Math.round(sum(db.player, p => p.thatch) / Math.max(1, db.player.length))}`)}
      ${stat('Thatch moved 24h', sum(recent, r => Math.abs(r.amount)).toLocaleString(), `${recent.length} changes`)}
      ${stat('Islands', published, `${db.island.filter(i => !i.published_at_ms && !i.deleted_at_ms).length} drafts · ${reported.length} reported`)}
    </div>
    <div class="card"><h2>Thatch flow · last 30 days</h2>${dailyChart(log)}</div>
    <div class="grid">
      <div class="card"><h2>Most bought seeds</h2>${barList(buys, id => ref('crop', id), 'var(--thatch)')}</div>
      <div class="card"><h2>Most Thatch from sales</h2>${barList([...sales].sort((a, b) => b[1] - a[1]).slice(0, 8), id => ref('crop', id))}</div>
      <div class="card"><h2>Richest players</h2>${barList(rich, id => ref('player', id), 'var(--thatch)')}</div>
    </div>
    <div class="card"><h2>Latest activity</h2>${table('latest', latest, logColumns)}</div>`;
}

const logColumns = [
  { key: 'created_at', label: 'When' },
  { key: 'somnium_id', label: 'Player' },
  { key: 'amount', label: 'Amount', num: true, render: r => amount(r.amount) },
  { key: 'reason', label: 'Reason', render: r => `<span class="pill ${r.reason === 'sell' ? 'ok' : r.reason === 'admin' ? '' : 'warn'}">${esc(r.reason)}</span>` },
  { key: 'item_id', label: 'Item', render: r => r.item_id ? ref('crop', r.item_id) : '<span class="when">—</span>' },
  { key: 'room', label: 'Room / note', render: r => r.reason === 'admin' ? esc(r.room) : ref('room', r.room) },
  { key: 'balance_after', label: 'Balance', num: true, render: r => thatch(r.balance_after) },
];

function players() {
  const text = (ui.filters.players ?? '').toLowerCase();
  const on = onlineIds();
  const lastSeen = new Map();
  for (const l of db.login) if (!lastSeen.has(l.somnium_id) || lastSeen.get(l.somnium_id) < l.updated_at) lastSeen.set(l.somnium_id, l.updated_at);
  const rows = db.player.filter(p => !text || p.name.toLowerCase().includes(text) || p.somnium_id.includes(text));
  ui.sort.players ??= { i: 6, asc: false };
  return `
    <div class="head"><h1>Players</h1><span class="grow"></span><input class="search" data-filter="players" placeholder="Search name or Somnium id" value="${esc(ui.filters.players ?? '')}"></div>
    ${table('players', rows, [
      { key: 'somnium_id', label: 'Player', sort: r => r.name.toLowerCase() },
      { key: 'thatch', label: 'Thatch', num: true, render: r => thatch(r.thatch) },
      { key: 'bays', label: 'Bays', num: true },
      { key: 'keys', label: 'Keys', sort: r => keysOf(r.somnium_id).length, render: r => keysOf(r.somnium_id).map(k => `<span class="pill">${esc(k)}</span>`).join(' ') || '<span class="when">—</span>' },
      { key: 'can_create', label: 'Can create' },
      { key: 'online', label: 'Online', sort: r => on.has(r.somnium_id) ? 1 : 0, render: r => on.has(r.somnium_id) ? online().filter(l => l.somnium_id === r.somnium_id).map(l => ref('room', l.room)).join(' ') : '<span class="when">offline</span>' },
      { key: 'last', label: 'Last seen', sort: r => lastSeen.get(r.somnium_id) ?? r.updated_at, render: r => when(lastSeen.get(r.somnium_id) ?? r.updated_at) },
      { key: 'created_at', label: 'First seen' },
    ], { onRow: r => `#/players/${r.somnium_id}` })}`;
}

function player(id) {
  const p = db.player.find(x => x.somnium_id === id);
  if (!p) return `<div class="head"><h1>No player ${esc(id)}</h1></div>`;
  const keys = keysOf(id);
  const knownKeys = [...new Set(['warehouse', ...db.keys.map(k => k.key)])];
  const history = db.thatch_log.filter(r => r.somnium_id === id).sort((a, b) => b.created_at - a.created_at);
  const almanac = db.almanac_entry.filter(r => r.somnium_id === id);
  const shelves = db.warehouse.filter(r => r.somnium_id === id).sort((a, b) => a.socket - b.socket);
  const access = db.plot_access.filter(r => r.somnium_id === id);
  const logins = db.login.filter(r => r.somnium_id === id);
  const earned = sum(history.filter(r => r.amount > 0), r => r.amount);
  const spent = -sum(history.filter(r => r.amount < 0), r => r.amount);
  return `
    <div class="head">
      <div class="avatar" style="background:${hue(id)}">${esc(initial(p.name))}</div>
      <div><h1>${esc(p.name)}</h1><p class="sub mono">${esc(id)}</p></div>
      <span class="grow"></span><a href="#/players" class="sub">All players</a>
    </div>
    <div class="stats">
      ${stat('Thatch', thatch(p.thatch))}
      ${stat('Earned · 30d', earned.toLocaleString(), `${history.filter(r => r.reason === 'sell').length} sales`)}
      ${stat('Spent · 30d', spent.toLocaleString(), `${history.filter(r => r.reason === 'buy').length} seeds`)}
      ${stat('Almanac', almanac.length, `of ${db.plant.length} plants`)}
      ${stat('Warehouse', `${shelves.length} items`, `${p.bays} bays`)}
    </div>
    <div class="profile">
      <div class="card"><h2>Keys</h2>
        <div class="keychips">${keys.map(k => `<span class="keychip">${esc(k)}<button class="danger tiny" data-act="revoke" data-key="${esc(k)}">Take</button></span>`).join('') || '<span class="when">No keys</span>'}</div>
        <div class="row" style="margin-top:12px"><input id="newKey" list="keyList" placeholder="key, e.g. warehouse"><datalist id="keyList">${knownKeys.map(k => `<option value="${esc(k)}">`).join('')}</datalist><button data-act="grant">Give key</button></div>
      </div>
      <div class="card"><h2>Thatch</h2>
        <div class="row"><input id="thatchAmount" type="number" class="small" placeholder="amount" min="1"><input id="thatchNote" placeholder="note (shown in the log)" style="flex:1"></div>
        <div class="row" style="margin-top:8px"><button data-act="give">Give</button><button class="danger" data-act="take">Take</button></div>
      </div>
      <div class="card"><h2>Permissions</h2>
        <dl class="kv">
          <dt>Warehouse bays</dt><dd class="row"><input id="bays" type="number" class="small" min="0" value="${p.bays}"><button class="ghost" data-act="bays">Save</button></dd>
          <dt>Island creation</dt><dd><label class="switch"><input type="checkbox" data-act="create" ${p.can_create ? 'checked' : ''}><span></span>${p.can_create ? 'Allowed' : 'Blocked'}</label></dd>
          <dt>First seen</dt><dd>${when(p.created_at)}</dd>
          <dt>Devices</dt><dd>${logins.map(l => `<div><span class="mono" title="${esc(l.identity)}">${esc(String(l.identity).replace(/^0x/, '').slice(0, 10))}…</span> ${l.room ? ref('room', l.room) : when(l.updated_at)}</div>`).join('') || '—'}</dd>
          <dt>Plots now</dt><dd>${access.map(a => `<div>${esc(a.plot_id)} in ${ref('instance', a.instance_id)}</div>`).join('') || '—'}</dd>
        </dl>
      </div>
    </div>
    <div class="grid">
      <div><h2>Almanac</h2>${table('almanac', almanac, [
        { key: 'plant_id', label: 'Plant', sort: r => cropName(r.plant_id) ?? r.plant_id },
        { key: 'planted', label: 'Planted', num: true }, { key: 'harvested', label: 'Harvested', num: true },
        { key: 'sold', label: 'Sold', num: true }, { key: 'best_sale', label: 'Best sale', num: true, render: r => thatch(r.best_sale) },
      ], { empty: 'No crops collected' })}</div>
      <div><h2>Warehouse</h2>${table('shelves', shelves, [
        { key: 'socket', label: 'Box', num: true, render: r => `Bay ${Math.floor(r.socket / 8) + 1} · box ${(r.socket % 8) + 1}` },
        { key: 'item_id', label: 'Item' }, { key: 'updated_at', label: 'Stored' },
      ], { empty: 'Empty warehouse' })}</div>
    </div>
    <div><h2>Thatch history</h2>${table('history', history, logColumns.filter(c => c.key !== 'somnium_id'), { empty: 'No Thatch changes in 30 days' })}</div>`;
}

function rooms() {
  const ids = new Set([...db.instance.map(i => i.instance_id), ...online().map(l => instanceOf(l.room))]);
  const rows = [...ids].map(id => {
    const inst = db.instance.find(i => i.instance_id === id);
    const points = db.buy_point.filter(b => b.instance_id === id);
    return {
      id, inst,
      people: [...new Set(online().filter(l => instanceOf(l.room) === id).map(l => l.somnium_id))],
      plots: db.plot.filter(p => p.instance_id === id).length,
      slots: db.plant_slot.filter(s => s.instance_id === id).length,
      sold: points.filter(b => b.sold).length, points: points.length,
    };
  });
  return `
    <div class="head"><h1>Rooms</h1><span class="grow"></span><span class="sub">Open world instances; a room closes when its last player leaves</span></div>
    ${table('rooms', rows, [
      { key: 'id', label: 'Room', render: r => ref('instance', r.id) },
      { key: 'people', label: 'Players', sort: r => r.people.length, render: r => r.people.map(p => ref('player', p)).join(' ') || '<span class="when">nobody</span>' },
      { key: 'cycle', label: 'Cycle', num: true, sort: r => r.inst?.cycle ?? 0, render: r => r.inst?.cycle ?? '—' },
      { key: 'restock', label: 'Next restock', sort: r => r.inst?.next_restock_ms ?? 0, render: r => r.inst ? when(new Date(r.inst.next_restock_ms)) : '—' },
      { key: 'plots', label: 'Plots', num: true }, { key: 'slots', label: 'Planted', num: true },
      { key: 'points', label: 'Shop', num: true, render: r => `${r.sold}/${r.points} sold` },
      { key: 'opened', label: 'Opened', sort: r => r.inst?.created_at ?? 0, render: r => when(r.inst?.created_at) },
    ], { onRow: r => `#/rooms/${r.id}`, empty: 'No open rooms' })}`;
}

function room(id) {
  const plots = db.plot.filter(p => p.instance_id === id);
  return `
    <div class="head"><h1>${esc(instanceLabel(id))}</h1><span class="sub mono">${esc(id)}</span><span class="grow"></span><a href="#/rooms" class="sub">All rooms</a></div>
    <div class="grid">
      <div><h2>Plots</h2>${table('roomPlots', plots, [
        { key: 'plot_id', label: 'Plot' }, { key: 'owner_somnium_id', label: 'Owner' },
        { key: 'team', label: 'Team', render: r => db.plot_access.filter(a => a.plot_key === r.key && a.somnium_id !== r.owner_somnium_id).map(a => ref('player', a.somnium_id)).join(' ') || '—' },
        { key: 'created_at', label: 'Claimed' },
      ], { empty: 'No plots claimed' })}</div>
      <div><h2>Planted</h2>${table('roomSlots', db.plant_slot.filter(s => s.instance_id === id), [
        { key: 'plot_id', label: 'Plot' }, { key: 'slot_index', label: 'Slot', num: true }, { key: 'seed_id', label: 'Crop' },
        { key: 'planter_somnium_id', label: 'Planter' }, { key: 'planted_at', label: 'Planted', render: r => when(new Date(r.planted_at)) },
      ], { empty: 'Nothing planted' })}</div>
    </div>
    <div><h2>Shop</h2>${table('roomShop', db.buy_point.filter(b => b.instance_id === id), [
      { key: 'buy_point_id', label: 'Buy point' }, { key: 'item_id', label: 'Item' }, { key: 'sold', label: 'Sold' },
      { key: 'pinned', label: 'Pinned' }, { key: 'rarity', label: 'Rarity', num: true }, { key: 'updated_at', label: 'Updated' },
    ], { empty: 'No buy points' })}</div>`;
}

function economy() {
  const f = ui.filters;
  const rows = db.thatch_log.filter(r => (!f.logPlayer || r.somnium_id === f.logPlayer) && (!f.logReason || r.reason === f.logReason) && (!f.logCrop || r.item_id === f.logCrop));
  const reasons = [...new Set(db.thatch_log.map(r => r.reason))];
  const option = (value, label, selected) => `<option value="${esc(value)}"${selected === value ? ' selected' : ''}>${esc(label)}</option>`;
  const byReason = reasons.map(reason => [reason, sum(rows.filter(r => r.reason === reason), r => r.amount)]);
  if (!ui.sort.economy) ui.sort.economy = { i: 0, asc: false };
  return `
    <div class="head"><h1>Thatch log</h1><span class="grow"></span>
      <select data-filter="logPlayer">${option('', 'All players', f.logPlayer ?? '')}${[...db.player].sort((a, b) => a.name.localeCompare(b.name)).map(p => option(p.somnium_id, p.name, f.logPlayer)).join('')}</select>
      <select data-filter="logReason">${option('', 'All reasons', f.logReason ?? '')}${reasons.map(r => option(r, r, f.logReason)).join('')}</select>
      <select data-filter="logCrop">${option('', 'All crops', f.logCrop ?? '')}${[...db.seed, ...db.crop, ...db.item].map(r => option(r.id, cropName(r.id), f.logCrop)).join('')}</select>
    </div>
    <div class="stats">${stat('Changes', rows.length)}${byReason.map(([reason, total]) => stat(reason, amount(total))).join('')}</div>
    ${table('economy', rows, logColumns)}`;
}

function crops() {
  const log = db.thatch_log;
  const bought = count(log.filter(r => r.reason === 'buy'), r => r.item_id);
  const sold = count(log.filter(r => r.reason === 'sell'), r => r.item_id);
  const byId = rows => new Map(rows.map(r => [r.id, r]));
  const buyable = byId(db.buyable), sellable = byId(db.sellable), plants = byId(db.plant);
  const rows = db.seed.map(s => {
    const cropId = plants.get(s.plant_id)?.crop_id ?? '';
    const b = buyable.get(s.id);
    return { seed_id: s.id, crop_id: cropId, display_name: s.display_name, buy_price: b?.price ?? 0, sell_value: sellable.get(cropId)?.price ?? 0,
      spawn_weight: b?.spawn_weight ?? 0, is_public: b?.is_public ?? false, available: s.available, singleton: s.singleton, sent_to: s.sent_to };
  });
  const input = (r, field, step = 1) => `<input type="number" class="small" step="${step}" min="0" data-crop="${esc(r.seed_id)}" data-field="${field}" value="${r[field]}">`;
  const check = (r, field) => `<input type="checkbox" data-crop="${esc(r.seed_id)}" data-field="${field}" ${r[field] ? 'checked' : ''}>`;
  return `
    <div class="head"><h1>Crops</h1><span class="grow"></span><span class="sub">Edit a row, then Save it. Making a singleton available brings it home from its room.</span></div>
    ${table('crops', rows, [
      { key: 'seed_id', label: 'Crop', sort: r => r.display_name },
      { key: 'buy_price', label: 'Buy', num: true, render: r => input(r, 'buy_price') },
      { key: 'sell_value', label: 'Sell', num: true, render: r => input(r, 'sell_value') },
      { key: 'spawn_weight', label: 'Weight', num: true, render: r => input(r, 'spawn_weight', 0.01) },
      { key: 'is_public', label: 'Public', render: r => check(r, 'is_public') },
      { key: 'available', label: 'Available', render: r => `<span class="row">${check(r, 'available')}${r.singleton ? '<span class="pill warn">singleton</span>' : ''}</span>` },
      { key: 'sent_to', label: 'Sent to' },
      { key: 'bought', label: 'Bought 30d', num: true, sort: r => bought.get(r.seed_id) ?? 0, render: r => bought.get(r.seed_id) ?? 0 },
      { key: 'sold', label: 'Sold 30d', num: true, sort: r => sold.get(r.crop_id) ?? 0, render: r => sold.get(r.crop_id) ?? 0 },
      { key: 'save', label: '', render: r => `<button class="ghost tiny" data-act="crop" data-id="${esc(r.seed_id)}" data-crop-id="${esc(r.crop_id)}">Save</button>` },
    ])}`;
}

function islands() {
  const status = i => i.deleted_at_ms ? '<span class="pill bad">deleted</span>' : i.reported ? '<span class="pill bad">reported</span>' : i.published_at_ms ? '<span class="pill ok">published</span>' : '<span class="pill">draft</span>';
  const rows = [...db.island].sort((a, b) => Number(b.reported) - Number(a.reported));
  return `
    <div class="head"><h1>Islands</h1><span class="grow"></span><span class="sub">A deleted island leaves new seeds at midnight and is purged 48 h later</span></div>
    ${table('islands', rows, [
      { key: 'island_id', label: 'Island', sort: r => r.island_id },
      { key: 'category', label: 'Category' }, { key: 'uploader', label: 'Uploader' },
      { key: 'status', label: 'Status', sort: r => r.deleted_at_ms ? 3 : r.reported ? 0 : r.published_at_ms ? 1 : 2, render: status },
      { key: 'published_at_ms', label: 'Published', render: r => r.published_at_ms ? when(new Date(r.published_at_ms)) : '—' },
      { key: 'created_at', label: 'Created' },
      { key: 'act', label: '', render: r => r.deleted_at_ms ? '' : `<span class="row"><button class="ghost tiny" data-act="report" data-id="${r.island_id}" data-on="${r.reported ? 0 : 1}">${r.reported ? 'Clear report' : 'Hide (report)'}</button><button class="danger tiny" data-act="deleteIsland" data-id="${r.island_id}">Delete</button></span>` },
    ])}`;
}

function config() {
  return `
    <div class="head"><h1>Settings</h1><span class="grow"></span><span class="sub">World settings the module reads by key</span></div>
    ${table('config', db.config, [
      { key: 'key', label: 'Setting', render: r => `<code>${esc(r.key)}</code>` },
      { key: 'value', label: 'Value', render: r => `<input data-config="${esc(r.key)}" value="${esc(r.value)}">` },
      { key: 'updated_at', label: 'Changed' },
      { key: 'act', label: '', render: r => `<span class="row"><button class="ghost tiny" data-act="config" data-id="${esc(r.key)}">Save</button><button class="danger tiny" data-act="deleteConfig" data-id="${esc(r.key)}">Remove</button></span>` },
    ])}
    <div class="card"><h2>Add a setting</h2><div class="row"><input id="newConfigKey" list="configHints" placeholder="key"><datalist id="configHints"><option value="plot_grace_seconds"><option value="restock_seconds"><option value="starting_balance"></datalist><input id="newConfigValue" placeholder="value"><button data-act="addConfig">Add</button></div></div>`;
}

function logView() {
  const s = ui.logs;
  const text = s.text.toLowerCase();
  const rows = s.rows.filter(r => (s.level === 'all' || r.level === s.level) && (!text || `${r.message} ${r.function ?? ''}`.toLowerCase().includes(text))).reverse();
  const levels = ['all', 'Error', 'Warn', 'Info', 'Debug'];
  return `
    <div class="head"><h1>Server logs</h1><span class="grow"></span>
      <div class="tabs">${levels.map(l => `<button data-level="${l}" class="${s.level === l ? 'on' : ''}">${l}</button>`).join('')}</div>
      <input class="search" data-logtext placeholder="Filter messages" value="${esc(s.text)}">
      <select data-loglines>${[200, 500, 2000, 5000].map(n => `<option${n === s.lines ? ' selected' : ''}>${n}</option>`).join('')}</select>
      <label class="switch"><input type="checkbox" data-follow ${s.follow ? 'checked' : ''}><span></span>Live</label>
    </div>
    <div class="logs">${rows.map(r => `<div class="log"><span class="when" title="${new Date(r.ts / 1000).toLocaleString()}">${new Date(r.ts / 1000).toLocaleString([], { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit' })}</span><span class="lv lv-${esc(r.level)}">${esc(r.level)}</span><span class="fn" title="${esc(r.target ?? '')}">${esc(r.function ?? '')}</span><span class="msg">${linkify(r.message ?? '')}</span></div>`).join('') || '<div class="empty">No log lines</div>'}</div>`;
}

let tableNames = null;
function tables(name) {
  const list = tableNames?.map(t => `<a href="#/tables/${t}" class="pill${t === name ? ' ok' : ''}" style="text-decoration:none">${t}</a>`).join(' ') ?? 'Loading…';
  const result = ui.sqlResult;
  return `
    <div class="head"><h1>Tables</h1><span class="grow"></span><span class="sub">Every table, with IDs shown as names. Read only.</span></div>
    <div class="row">${list}</div>
    <div class="card"><h2>SQL</h2><textarea id="sql" spellcheck="false">${esc(ui.sqlText ?? (name ? `SELECT * FROM ${name}` : 'SELECT * FROM player'))}</textarea><div class="row" style="margin-top:8px"><button data-act="sql">Run <kbd>Ctrl ⏎</kbd></button><span class="sub">${result ? `${result.rows.length} rows` : ''}</span></div></div>
    ${result?.error ? `<div class="card" style="border-color:var(--red)">${esc(result.error)}</div>` : ''}
    ${result?.rows ? table('sql', result.rows, Object.keys(result.rows[0] ?? {}).map(key => ({ key, label: key, long: true })), { empty: 'No rows' }) : ''}`;
}

async function loadSchema() {
  if (tableNames) return;
  const s = await schema();
  tableNames = s.tables.map(t => t.name).sort();
  adminReady = s.reducers.some(r => r.name === 'admin_grant_key');
}

async function runSql(query) {
  ui.sqlText = query;
  try { ui.sqlResult = { rows: await sql(query) }; } catch (error) { ui.sqlResult = { error: error.message }; }
  render();
}

const pages = { overview, players, rooms, economy, crops, islands, logs: logView, config, tables };

function route() {
  const [page = 'overview', arg] = location.hash.replace(/^#\/?/, '').split('/').map(decodeURIComponent);
  return { page: pages[page] ? page : 'overview', arg };
}

function render() {
  if (!db) return;
  const { page, arg } = route();
  document.querySelectorAll('#nav a').forEach(a => a.classList.toggle('on', a.dataset.page === page));
  const scroll = window.scrollY;
  const banner = adminReady ? '' : '<div class="card" style="border-color:var(--thatch)"><b style="color:var(--thatch)">Read only:</b> the live module has no Admin reducers yet. Publish <code>stdb/spacetimedb/Admin.cs</code> to enable keys, Thatch, crops, islands and settings.</div>';
  main.innerHTML = banner + (page === 'players' && arg ? player(arg) : page === 'rooms' && arg ? room(arg) : pages[page](arg));
  window.scrollY !== scroll && window.scrollTo(0, scroll);
}

async function fetchLogs() {
  try { ui.logs.rows = await logs(ui.logs.lines); } catch (error) { toast(`Logs: ${error.message}`, true); }
  if (route().page === 'logs') render();
}

function follow() {
  clearInterval(followTimer);
  if (ui.logs.follow && route().page === 'logs') followTimer = setInterval(fetchLogs, 4000);
}

async function navigate() {
  const { page, arg } = route();
  ui.sqlResult = null; ui.sqlText = null;
  render();
  if (page === 'logs') await fetchLogs();
  if (page === 'tables') {
    await loadSchema();
    if (arg) await runSql(`SELECT * FROM ${arg.replace(/\W/g, '')}`); else render();
  }
  follow();
}

const value = id => document.getElementById(id)?.value.trim() ?? '';

main.addEventListener('click', event => {
  const target = event.target.closest('[data-ref],[data-sort],[data-act],[data-level],[data-go]');
  if (!target) return;
  const { arg } = route();
  if (target.dataset.ref) {
    event.stopPropagation();
    const { ref: kind, id } = target.dataset;
    location.hash = kind === 'player' ? `#/players/${id}` : kind === 'instance' ? `#/rooms/${id}` : kind === 'crop' ? '#/crops' : kind === 'island' ? '#/islands' : location.hash;
    return;
  }
  if (target.dataset.sort) {
    const [id, i] = target.dataset.sort.split(':');
    const prev = ui.sort[id];
    ui.sort[id] = { i: Number(i), asc: prev?.i === Number(i) ? !prev.asc : false };
    return render();
  }
  if (target.dataset.level) { ui.logs.level = target.dataset.level; return render(); }
  if (target.dataset.go && !event.target.closest('input,button,select')) { location.hash = target.dataset.go; return; }
  const a = target.dataset.act;
  const id = target.dataset.id;
  const name = playerName(arg) ?? arg;
  if (a === 'grant' && value('newKey')) return act('AdminGrantKey', [arg, value('newKey')], `Gave ${name} the ${value('newKey')} key`);
  if (a === 'revoke' && confirm(`Take the ${target.dataset.key} key from ${name}?`)) return act('AdminRevokeKey', [arg, target.dataset.key], `Took the ${target.dataset.key} key from ${name}`);
  if (a === 'bays') return act('AdminSetBays', [arg, Math.max(0, Number(value('bays')) | 0)], `${name} now has ${value('bays')} bays`);
  if (a === 'give' || a === 'take') {
    const n = Math.abs(Number(value('thatchAmount')) | 0);
    if (!n) return toast('Enter an amount', true);
    if (a === 'take' && !confirm(`Take ${n} Thatch from ${name}?`)) return;
    return act('AdminAdjustThatch', [arg, a === 'give' ? n : -n, value('thatchNote')], `${a === 'give' ? 'Gave' : 'Took'} ${n} Thatch ${a === 'give' ? 'to' : 'from'} ${name}`);
  }
  if (a === 'crop') {
    const field = f => main.querySelector(`[data-crop="${CSS.escape(id)}"][data-field="${f}"]`);
    const cropId = target.dataset.cropId;
    if (cropId) await call('AdminSetSellable', [cropId, Number(field('sell_value').value) | 0]);
    return act('AdminSetSeed', [id, Number(field('buy_price').value) | 0, Number(field('spawn_weight').value), field('is_public').checked, field('available').checked], `Saved ${cropName(id)}`);
  }
  if (a === 'report') return act('AdminSetReported', [Number(id), target.dataset.on === '1'], target.dataset.on === '1' ? 'Island hidden' : 'Report cleared');
  if (a === 'deleteIsland' && confirm('Delete this island? It is purged 48 hours from now.')) return act('AdminDeleteIsland', [Number(id)], 'Island deleted');
  if (a === 'config') return act('AdminSetConfig', [id, main.querySelector(`[data-config="${CSS.escape(id)}"]`).value], `Saved ${id}`);
  if (a === 'deleteConfig' && confirm(`Remove the ${id} setting? The module falls back to its default.`)) return act('AdminDeleteConfig', [id], `Removed ${id}`);
  if (a === 'addConfig' && value('newConfigKey')) return act('AdminSetConfig', [value('newConfigKey'), value('newConfigValue')], `Added ${value('newConfigKey')}`);
  if (a === 'sql') return runSql(value('sql'));
});

main.addEventListener('change', event => {
  const t = event.target;
  if (t.dataset.filter) { ui.filters[t.dataset.filter] = t.value; return render(); }
  if (t.dataset.act === 'create') {
    const name = playerName(route().arg);
    return act('AdminSetCanCreate', [route().arg, t.checked], `${name} ${t.checked ? 'may' : 'may not'} create islands`);
  }
  if ('loglines' in t.dataset) { ui.logs.lines = Number(t.value); return fetchLogs(); }
  if ('follow' in t.dataset) { ui.logs.follow = t.checked; follow(); }
});

main.addEventListener('input', event => {
  const t = event.target;
  if (t.dataset.filter === 'players' || 'logtext' in t.dataset) {
    if (t.dataset.filter) ui.filters.players = t.value; else ui.logs.text = t.value;
    const pos = t.selectionStart;
    render();
    const again = main.querySelector(t.dataset.filter ? '[data-filter="players"]' : '[data-logtext]');
    again.focus();
    again.setSelectionRange(pos, pos);
  }
});

main.addEventListener('keydown', event => {
  if (event.target.id === 'sql' && event.key === 'Enter' && (event.ctrlKey || event.metaKey)) runSql(event.target.value);
});

document.addEventListener('keydown', event => {
  if (event.key === 'r' && !event.target.closest('input,textarea,select') && !event.ctrlKey && !event.metaKey) document.getElementById('refresh').click();
});

document.getElementById('refresh').addEventListener('click', async () => {
  await reload();
  if (route().page === 'logs') await fetchLogs();
  render();
  toast('Refreshed');
});

const raw = document.getElementById('raw');
raw.checked = localStorage.getItem('raw') === '1';
document.body.classList.toggle('raw', raw.checked);
raw.addEventListener('change', () => {
  localStorage.setItem('raw', raw.checked ? '1' : '0');
  document.body.classList.toggle('raw', raw.checked);
});

window.addEventListener('hashchange', navigate);

try {
  const { database, host } = await info();
  document.getElementById('db').textContent = `${database} · ${new URL(host).host}`;
  await reload();
  await loadSchema();
  await navigate();
} catch (error) {
  main.innerHTML = `<div class="card" style="border-color:var(--red)"><h2>Could not load the database</h2><p class="mono">${esc(error.message)}</p></div>`;
}
