const headers = { 'X-Garden-Admin': '1' };

async function ok(response) {
  if (!response.ok) throw new Error((await response.text()) || `${response.status} ${response.statusText}`);
  return response;
}

function convert(type, value) {
  if (value == null) return value;
  if (type.Product) {
    const elements = type.Product.elements;
    const only = elements.length === 1 ? elements[0].name?.some : null;
    if (only === '__timestamp_micros_since_unix_epoch__') return new Date(Number(value[0]) / 1000);
    if (only === '__identity__' || only === '__connection_id__') return String(value[0]);
    if (only === '__time_duration_micros__') return { durationMs: Number(value[0]) / 1000 };
    return Object.fromEntries(elements.map((element, i) => [element.name?.some ?? i, convert(element.algebraic_type, value[i])]));
  }
  if (type.Sum) {
    const [tag, inner] = Array.isArray(value) ? value : Object.entries(value)[0];
    const variant = type.Sum.variants[Number(tag)] ?? type.Sum.variants.find(v => v.name?.some === tag);
    const name = variant?.name?.some;
    if (name === 'none') return null;
    if (name === 'some') return convert(variant.algebraic_type, inner);
    return { [name]: convert(variant.algebraic_type, inner) };
  }
  if (type.Array) return value.map(item => convert(type.Array, item));
  return value;
}

export async function sql(query) {
  const response = await ok(await fetch('/api/sql', { method: 'POST', headers, body: query }));
  const [result] = await response.json();
  const columns = result.schema.elements.map(element => element.name?.some);
  const types = result.schema.elements.map(element => element.algebraic_type);
  return result.rows.map(row => Object.fromEntries(columns.map((column, i) => [column, convert(types[i], row[i])])));
}

export async function call(reducer, args) {
  await ok(await fetch(`/api/call/${reducer}`, { method: 'POST', headers, body: JSON.stringify(args) }));
}

export async function logs(lines) {
  const text = await (await ok(await fetch(`/api/logs?lines=${lines}`, { headers }))).text();
  return text.split('\n').filter(Boolean).map(line => {
    try { return JSON.parse(line); } catch { return { level: 'Info', ts: 0, message: line }; }
  });
}

export async function schema() {
  return (await ok(await fetch('/api/schema', { headers }))).json();
}

export async function info() {
  return (await ok(await fetch('/api/info', { headers }))).json();
}

const queries = {
  player: 'SELECT * FROM player',
  keys: 'SELECT * FROM keys',
  login: 'SELECT * FROM login',
  seed: 'SELECT * FROM seed',
  plant: 'SELECT * FROM plant',
  crop: 'SELECT * FROM crop',
  item: 'SELECT * FROM item',
  buyable: 'SELECT * FROM buyable',
  sellable: 'SELECT * FROM sellable',
  island: 'SELECT island_id, name, category, deleted_at_ms, created_at, updated_at, reported, uploader, published_at_ms FROM island',
  instance: 'SELECT * FROM instance',
  plot: 'SELECT * FROM plot',
  plot_access: 'SELECT * FROM plot_access',
  plant_slot: 'SELECT * FROM plant_slot',
  buy_point: 'SELECT * FROM buy_point',
  warehouse: 'SELECT * FROM warehouse',
  almanac_entry: 'SELECT * FROM almanac_entry',
  thatch_log: 'SELECT * FROM thatch_log',
  config: 'SELECT * FROM config',
  plot_release: 'SELECT * FROM plot_release',
};

export async function loadAll() {
  const entries = await Promise.all(Object.entries(queries).map(async ([table, query]) => [table, await sql(query)]));
  return Object.fromEntries(entries);
}
