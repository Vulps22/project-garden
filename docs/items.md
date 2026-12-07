---
aliases:
  - "Items"
tags:
  - mechanic
  - game
---
# Items

Everything that can be dropped in the world is an item: an `ItemEntity`, scoped `item.` (not a plant), `seed.` (not
grown) or `crop.` (harvested). This doc is mostly about items in the `item.` scope found on an island's buy point
socket, carried to the hut and kept there: while one is in the hut, its owner has its upgrade in every session from
the moment they join. Upgrade seeds ([[warehouse]]) are planted each session; an item is not.

## The design

**Status (2026-11-30):** refined with Vulps, not built.

- **A socket rolls a buy point, an item, or nothing.** About one island in twenty holds an item; landmarks more often.
- **Free to take, sold for a little.** An item costs nothing and sells for a little Thatch at any sell point.
- **Found once.** An item taken from its socket is not put back for the rest of the session in that instance.
- **Delivered to the hut, not planted.** Carried into a hut, it is installed: its owner gets its upgrade, and the hut's
  interior changes for good (the backpack hangs on a coatrack by the door).
- **Every viewer sees their own items** in every hut, as with the warehouse: the fixtures are a local rendering of the
  viewer's own keys, and nothing about them goes on the wire.
- **Removed, it stops.** Taking the item off its fixture and out of the hut cancels its upgrade and puts it back in
  the hand. Loose at the end of the session, it is lost, unless it was put in the warehouse.
- **One of a kind, or stacking: each item says which.** Backpacks stack: more backpacks, more space. Nails and
  wooden planks stack too, and grow the warehouse.
- **Items unlock the warehouse;** the warehouse seed is dropped.

> [!question] Open
> - Warehouse materials (nails, planks): they may go into the warehouse rather than the hut, through a mini-game of
>   the warehouse's own. Parked until much later.

## The backpack

**Status (2026-11-30):** refined with Vulps, not built.

A small warehouse worn on the back, for one session.

- **Worn.** A player with the backpack has it on their back. The coatrack in the hut is visual feedback that the
  account has it.
- **Opened by taking it off:** off the back, it shows a 3 × 3 grid of nine bubbles.
- **Anything goes in a bubble:** a seed, a plant, anything that can be carried.
- **Closed by putting it back on**, or by moving out of its range (about 2 m). Closing stores what is in the bubbles
  in the database and despawns it from the world; opening spawns it back into its bubbles.
- **Cleared when the Plot clears** ([[plot-ownership#Departures|plot-ownership → Departures]]). The warehouse keeps
  things between sessions; the backpack does not.
- **Fewer backpacks, less space:** taking one out of the hut or selling it loses whatever no longer fits. It is gone.
- **Seen by everyone:** the backpack on a back and an open grid are in the world like any carried thing, and what is
  in an open bubble is a spawned `ItemEntity`.

## The tables

**Status (2026-12-07):** built and published; the reset ran on maincloud 2026-12-07 23:29 UTC (753 rows deleted, 24 players back to 10 Thatch and no bays, 27 islands kept); untested in-world.

- **Every `ItemEntity` id has a row**, in the table its scope names: the id is `<table>.<name>` (`seed.beetroot`,
  `crop.beetroot`, `item.backpack`). A reducer refuses an id with no row, so the warehouse can hold more than seeds
  and nothing unknown gets in.
- **A table per scope,** each with the name and text every row needs:
  - `Seed`: the plant it grows, and `singleton` (one per instance: the seed is the singleton, wherever it comes from).
  - `Plant`: growth, ripen, wither, upgrade bonus, buff, the crop it bears. Keyed `plant.<name>`, so something other
    than a seed could one day be planted ([[todolist]]: the sword). The Almanac is keyed by plant: one entry counts
    its seeds planted, its harvests and its crops sold.
  - `Crop`: the produce after harvest; only its name for now.
  - `Item`: the key it grants, whether it stacks. Scrolls are items too, and the SPS receiver: on the dev market and
    nothing else.
- **A trait with data of its own is a table:** `Buyable` (id, price, buy point weight), `Sellable` (id, price),
  `Lootable` (id, socket weight). A row is the trait; no row, no trait. The buy point roll reads `Buyable`, the socket
  roll reads `Lootable`, so a scroll can never be sold or rolled.
- **A yes/no is a flag** on each scope table: `storable` and `dev_market`, defaulting to false. The dev market shows
  exactly what `dev_market` marks.
- **Everything the dev market spawns carries the dev flag,** on its `ItemEntity`, and keeps it through everything it
  becomes (a dev seed's plant and crops, as `Produce.InheritDev` does today). Dev things are never stored and never
  counted in the Almanac.
- **Rows are added** by a one-use reducer or by hand, never by `Init`: `catalog_seed` and `catalog_item`, called by
  `stdb/catalog.mjs` from `stdb/catalog.json`.
- **The cutover is a reset** (Vulps, 2026-12-07): everything but islands, logins, config and the players themselves is
  emptied, and every player starts again at `starting_balance` with no bays. Three publishes, never `--delete-data`:
  P1 (commit `58b708b`) adds `reset_for_items`, run once with nobody in-world; P2 (`stdb/migrations/items-p2`) keeps
  only the tables still holding rows, so every emptied one is dropped; P3 (`stdb/spacetimedb`) brings them back in
  their new shape with the item tables, then `catalog.mjs load`. The crop table is exported to `catalog.json` just
  before, `spotlight_tulip` renamed `tulip`. Columns are named for what they hold: `almanac_entry.plant_id`,
  `buy_point.item_id` and `item_net_id`, `thatch_log.item_id`; `plant_slot.seed_id` holds the seed planted.
- **A plant bears a crop row whenever it has produce,** sellable or not: the rain cloud is `crop.rain_cloud` with no
  `sellable` row.
- **A stored crop keeps its scale.** Warehouse and backpack rows carry a `scale` column (appended, `[Default(1)]`), so a
  buffed crop comes back as big, and worth as much, as it went in; `sell_item` still bounds what it fetches.

## Engineering notes

**Status (2026-11-30):** proposed, not built.

- **Built on item entities** ([[economy#Item entities|economy → Item entities]]): one `ItemEntity` with a database id
  on everything that drops in the world, and a sell point accepting any the database marks sellable. These items are
  item entities, so that comes first.
- **`ItemEntity` carries the scoped id** (`seed.<name>`, `crop.<name>`, `item.<name>`), as `ItemIdentity` does
  today: either `ItemIdentity` becomes `ItemEntity`, or `ItemEntity` adds it. It brings what every droppable needs
  (`[RequireComponent]`): grabbable over the network, and `HoveringEntity` to float when a player drops it. Each new
  droppable prefab is still registered in the network prefab list by hand.
- **The sell point looks for `ItemEntity`**, not a crop, to decide whether to try a sale; `SellableEntity` is gone,
  folded into `ItemEntity`, because any item may be sellable and only the database says which. The world refuses
  only what the item's own state rules out (`ISaleSource.ReadyToSell`: unripe produce); `sell_item` approves or
  refuses the rest from `sellable`, and only its approval completes the sale. A fixed-price item is priced by the
  reducer; a crop's value comes from the world (`ISaleSource.SellValue`: its buffs and upgrades), bounded by the
  reducer.
- **The roll** extends `SpawnableIsland.OpenBuyPoints`: the same hash decides, per socket, buy point, item or nothing,
  and which item, by the Item table's weights. Every client agrees and nothing is sent ([[procgen-islands]]).
- **Taken once** is a row per instance and socket, like an island buy point staying sold
  ([[persistence#SpacetimeDB|persistence → SpacetimeDB]]). The master spawns the item when the row says it is there
  (`WorldBridge.Spawn` is master-only).
- **An installed item is a key.** Installing gives the player the item's row in `Keys`; removing deletes it. Having
  the row is having the upgrade, so it applies on join with no new state, and the world already listens
  (`KeysChanged`, `my_keys`). The warehouse unlock is the key `warehouse` today ([[warehouse-interior]]).
- **`install_item` and `remove_item`** are the only player-facing ways to change a key. `install_item` refuses an item
  that is not in the caller's instance, or a one-of-a-kind item the caller already has; `remove_item` refuses a key
  the caller does not hold. `GrantKey` and `RevokeKey` stay Vulps's.
- **The hut accepts, it does not observe:** an install zone in the hut, like `DeedClaimZone`, asks; the reducer
  decides; the item despawns on success and is refused back to the hand otherwise.
- **Each item has a fixture** in the `GardenIsland` hut prefab, off by default and shown while the viewer holds its key.
  Grabbing the item off its fixture asks `remove_item`, and the master spawns the physical item in the hand.
- **Storable:** the warehouse and the backpack hold anything by its `ItemEntity` id.
- **The backpack's bubbles** are rows like the warehouse's, a player's bubble (0 to 8) holding an `ItemEntity` id, in a
  table of their own so the warehouse never sees them. Closing is the warehouse's store with nine boxes; opening is its
  take-out. The module deletes a player's rows when their Garden clears, with the `Plot` rows that end then.
