// The item tables' first rows (docs/items.md → The tables), for the 2026-12 reset.
//   node catalog.mjs export <db>  writes catalog.json from the old crop table
//   node catalog.mjs load <db>    calls catalog_seed and catalog_item for every row of catalog.json
//   node catalog.mjs extras <db>  adds the items a database lacks, sets every installable and lootable row and the config
// Run from stdb/. The database is always named and spacetime.json is ignored; it is on maincloud unless SERVER names
// another (SERVER=local for a local test database).
import { execFileSync } from 'node:child_process';
import { readdirSync, readFileSync, writeFileSync } from 'node:fs';

const RENAMED = { spotlight_tulip: 'tulip' };
const PREFABS = '../Assets/#User/GrowAGarden/prefabs_crops/';
const BORNE = new Set(readdirSync(PREFABS).filter(f => f.startsWith('Produce_') && f.endsWith('.prefab'))
  .map(f => /_id: crop\.(\w+)/.exec(readFileSync(PREFABS + f, 'utf8'))?.[1]).filter(Boolean));
const ITEMS = [
  { name: 'deed', display_name: 'Deed', key: '', stacks: false, storable: false, dev_market: true, sell_price: 0 },
  { name: 'blank_scroll', display_name: 'Blank scroll', key: '', stacks: false, storable: false, dev_market: true, sell_price: 0 },
  { name: 'sps_receiver', display_name: 'SPS receiver', key: '', stacks: false, storable: false, dev_market: true, sell_price: 0 },
  { name: 'splif', display_name: 'Splif', key: '', stacks: false, storable: true, dev_market: true, sell_price: 0 },
  { name: 'backpack', display_name: 'Backpack', key: '', stacks: false, storable: true, dev_market: true, sell_price: 0 },
  { name: 'hammer', display_name: 'Hammer', key: '', stacks: false, storable: true, dev_market: true, sell_price: 0 },
  { name: 'crowbar', display_name: 'Crowbar', key: '', stacks: false, storable: true, dev_market: true, sell_price: 0 },
  { name: 'plank', display_name: 'Wooden Plank', key: '', stacks: false, storable: true, dev_market: true, sell_price: 0 },
  { name: 'fence_panel', display_name: 'Fence Panel', key: '', stacks: true, storable: true, dev_market: true, sell_price: 10 },
];
const INSTALLABLES = [
  { install_id: 'key.backpack', requires_id: 'item.backpack', qty: 1 },
  { install_id: 'key.backpack', requires_id: 'currency.thatch', qty: 5000 },
  { install_id: 'key.backpack.2', requires_id: 'item.backpack', qty: 1 },
  { install_id: 'key.backpack.2', requires_id: 'currency.thatch', qty: 5000 },
  { install_id: 'key.backpack.3', requires_id: 'item.backpack', qty: 1 },
  { install_id: 'key.backpack.3', requires_id: 'currency.thatch', qty: 5000 },
  { install_id: 'key.warehouse', requires_id: 'item.hammer', qty: 2 },
  { install_id: 'key.warehouse', requires_id: 'item.crowbar', qty: 1 },
  { install_id: 'key.warehouse', requires_id: 'currency.thatch', qty: 15000 },
  { install_id: 'warehouse.bay', requires_id: 'item.plank', qty: 5 },
  { install_id: 'warehouse.bay', requires_id: 'currency.thatch', qty: 100 },
  { install_id: 'key.fence_1_wood', requires_id: 'item.fence_panel', qty: 4 },
  { install_id: 'key.fence_1_wood', requires_id: 'currency.thatch', qty: 1000 },
  { install_id: 'key.fence_2_wood', requires_id: 'item.fence_panel', qty: 4 },
  { install_id: 'key.fence_2_wood', requires_id: 'currency.thatch', qty: 1000 },
  { install_id: 'key.fence_3_wood', requires_id: 'item.fence_panel', qty: 4 },
  { install_id: 'key.fence_3_wood', requires_id: 'currency.thatch', qty: 1000 },
];
const CONFIG = { installing_never_takes: '10' };
const LOOTABLES = [
  { id: 'item.plank', spawn_weight: 6 },
  { id: 'item.hammer', spawn_weight: 3 },
  { id: 'item.crowbar', spawn_weight: 2 },
  { id: 'item.backpack', spawn_weight: 1 },
  { id: 'item.fence_panel', spawn_weight: 6 },
];

const [mode, db] = process.argv.slice(2);
if (!db) { console.error('usage: node catalog.mjs export|load|extras <db>'); process.exit(1); }
const target = ['--no-config', '-s', process.env.SERVER || 'maincloud', db];
const spacetime = args => execFileSync('spacetime', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'inherit'] });
const arg = value => JSON.stringify(value);

if (mode === 'export') {
  const [result] = JSON.parse(spacetime(['sql', '--format', 'json', ...target, 'SELECT * FROM crop']));
  const columns = result.schema.elements.map(e => e.name.some);
  const seeds = result.rows.map(row => Object.fromEntries(columns.map((c, i) => [c, row[i]])))
    .map(c => ({
      name: RENAMED[c.seed_id] ?? c.seed_id, display_name: c.display_name, tagline: c.tagline, description: c.description,
      buy_price: c.buy_price, bears: BORNE.has(RENAMED[c.seed_id] ?? c.seed_id), sell_value: c.sell_value, spawn_weight: c.spawn_weight, is_public: c.is_public, singleton: c.singleton,
      growth: c.growth_duration, ripen: c.ripen_duration, wither: c.wither_duration, upgrade_bonus: c.upgrade_bonus, buff_multiplier: c.buff_multiplier,
    }))
    .sort((a, b) => a.name.localeCompare(b.name));
  writeFileSync('catalog.json', JSON.stringify({ seeds, items: ITEMS, installables: INSTALLABLES, config: CONFIG, lootables: LOOTABLES }, null, 2) + '\n');
  console.log(`catalog.json: ${seeds.length} seeds, ${ITEMS.length} items`);
} else if (mode === 'load') {
  const { seeds, items } = JSON.parse(readFileSync('catalog.json', 'utf8'));
  for (const s of seeds) {
    spacetime(['call', ...target, 'catalog_seed', ...[s.name, s.display_name, s.tagline, s.description, s.buy_price, s.bears, s.sell_value,
      s.spawn_weight, s.is_public, s.singleton, s.growth, s.ripen, s.wither, s.upgrade_bonus, s.buff_multiplier].map(arg)]);
    console.log(`seed.${s.name}`);
  }
  for (const i of items) {
    spacetime(['call', ...target, 'catalog_item', ...[i.name, i.display_name, i.key, i.stacks, i.storable, i.dev_market, i.sell_price].map(arg)]);
    console.log(`item.${i.name}`);
  }
} else if (mode === 'extras') {
  const { items, installables, config, lootables } = JSON.parse(readFileSync('catalog.json', 'utf8'));
  const [have] = JSON.parse(spacetime(['sql', '--format', 'json', ...target, 'SELECT id FROM item']));
  const present = new Set(have.rows.map(row => row[0]));
  for (const i of items.filter(i => !present.has(`item.${i.name}`))) {
    spacetime(['call', ...target, 'catalog_item', ...[i.name, i.display_name, i.key, i.stacks, i.storable, i.dev_market, i.sell_price].map(arg)]);
    console.log(`item.${i.name}`);
  }
  for (const n of installables) {
    spacetime(['call', ...target, 'admin_set_installable', ...[n.install_id, n.requires_id, n.qty].map(arg)]);
    console.log(`${n.install_id} needs ${n.qty} ${n.requires_id}`);
  }
  for (const l of lootables) {
    spacetime(['call', ...target, 'admin_set_lootable', ...[l.id, l.spawn_weight].map(arg)]);
    console.log(`${l.id} is loot at ${l.spawn_weight}`);
  }
  for (const [key, value] of Object.entries(config)) {
    spacetime(['call', ...target, 'admin_set_config', ...[key, value].map(arg)]);
    console.log(`config ${key} = ${value}`);
  }
} else {
  console.error('usage: node catalog.mjs export|load|extras <db>');
  process.exit(1);
}
