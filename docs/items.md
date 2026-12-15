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
socket, carried home and installed at an item point: once installed, its owner has what it gives in every session from
the moment they join. Upgrade seeds ([[warehouse]]) are planted each session; an install is for good.

## The design

**Status (2026-11-30):** refined with Vulps, not built.

- **A socket rolls a buy point, an item, or nothing.** About one island in twenty holds an item; landmarks more often.
  **Built and published (2026-12-08), untested in-world:** the sockets the seed opens keep their old odds; of those, 12% hold an item instead of a buy point (30% on a landmark). The item is picked by `lootable` weight (plank 6, hammer 3, crowbar 2, backpack 1). The first client to load the socket registers it (`register_loot`); the master spawns the item once, hanging at the socket, when someone is within 30 m, and records it (`loot_spawned`), so it never comes back in that instance. Taking hold of it takes it off the socket. `Islands/LootKeeper`, `stdb/spacetimedb/Loot.cs`.
- **Free to take, sold for a little.** An item costs nothing and sells for a little Thatch at any sell point.
- **Found once.** An item taken from its socket is not put back for the rest of the session in that instance.
- **Installed at an item point, not planted** ([[#Item points]]): the backpack hangs on a coatrack in the hut.
- **Installed for good.** An install is permanent; nothing takes it back out.
- **Loose at the end of the session, an item is lost,** unless it was put in the warehouse.
- **One of a kind, or stacking: each item says which.** Backpacks stack: more backpacks, more space. Nails and
  wooden planks stack too, and grow the warehouse.
- **Items unlock the warehouse;** the warehouse seed is dropped.

> [!question] Open
> - Warehouse materials (nails, planks): they may go into the warehouse rather than the hut, through a mini-game of
>   the warehouse's own. Parked until much later.

## The backpack

**Status (2026-12-12):** built (#54); module rehearsed on a local database, client compiles headless; untested in-world.

- **As built:** `Backpacks/BackpackKeeper` on SceneManager (message ids 30-32), `Backpacks/WornBackpack` on the
  network prefab `prefab_items/WornBackpack`, `Backpacks/BackpackBubble`; `stdb/spacetimedb/Backpack.cs` (`backpack`
  table, `backpack_put`, `backpack_take`, `my_backpack`); `BackpackPoint2` and `BackpackPoint3` on the coatrack
  (`ItemPoint._after`).
- **A networked object, a child of the avatar** (Vulps, 2026-12-12): the owner's client asks the master, which spawns
  their `WornBackpack` and names them its owner; it despawns it when they leave. Worn, every client makes it a child of
  the owner's avatar, on the humanoid chest bone (the spine, else the avatar root), 0.16 m behind it, so the avatar
  carries it. Held, the others follow the poses the owner sends on its messenger; open, it stands where it was put. Its
  owner announces where it is and which item sits in which bubble on the same messenger.
- **Worn by having `key.backpack`;** `key.backpack.2` and `.3` are the second and third bags (4 × 4, 5 × 5). Each
  costs what the first does (a backpack and 5000 Thatch), and is refused until the bag before it is installed.
- **Off and on:** grabbed off the back by its owner; let go within 0.45 m of the back it goes back on, anywhere else
  it stands there, facing them, and opens. B in 2D puts it down 0.8 m ahead, or back on. More than 2 m away, it closes.
- **Out of the way, and floating when open** (Vulps, 2026-12-12): not held, it is kinematic and weightless; its
  collider ignores its owner's own body (it stopped them walking backwards) and is off on every other client. Open,
  the model floats as a seed does on the ground (0.25 m up, bobbing 0.03 m, turning 20°/s); the grid does not turn.
- **Bubbles:** a vertical grid above the backpack, 0.24 m apart, the bottom row 0.65 m up. An item let go in a bubble
  (F in 2D) leaves the world and settles into it, shrunk to fit (0.16 m), as scenery like a warehouse box's item
  (`BubbleItem`, `Interaction/ItemScenery`), shown to everyone. Its owner grabs it to take it out: the row goes, the
  master spawns the real item at the hand and the hand moves onto it. A crop comes back picked and as big as it went
  in (`scale`); a seed bought; a found item taken. Opening and closing spawn and despawn nothing.

A small warehouse worn on the back, for one session.

- **Worn.** A player with the backpack has it on their back. The coatrack in the hut is visual feedback that the
  account has it.
- **Opened by taking it off:** off the back, it shows a 3 × 3 grid of nine bubbles.
- **Anything goes in a bubble:** a seed, a plant, anything that can be carried.
- **Closed by putting it back on**, or by moving out of its range (about 2 m). Closing stores what is in the bubbles
  in the database and despawns it from the world; opening spawns it back into its bubbles.
- **Cleared when the Plot clears** ([[plot-ownership#Departures|plot-ownership → Departures]]). The warehouse keeps
  things between sessions; the backpack does not.
- **Seen by everyone:** the backpack on a back and an open grid are in the world like any carried thing, and what is
  in an open bubble is a spawned `ItemEntity`.

## Item points

**Status (2026-12-08):** built and published 2026-12-08; tested in play mode against a throwaway database (the hologram and requirements, Add Thatch's floor through the database, a session install showing the real backpack and firing `Installed` once per point). A real backpack is not yet installed in-world: there is no loot.

- **As built:** `Interaction/ItemPoint`, `Persistence/InstallSession`, `Shaders/ItemHologram`; `stdb/spacetimedb/Installs.cs`; the coat rack and `BackpackPoint` in `DeedHut`, on the left wall between the window and the door; `prefab_items/Backpack` (networked, on the dev market) and `Backpack_Model` (what the point shows). Rows come from `catalog.mjs extras`.

A player finds an item lying on the ground, picks it up for free, carries it home ("carry" covers the backpack, once
there is one) and puts it into the matching item point.

- **`ItemPoint` is a component on a game object** holding an `install_id` and the item's model (its FBX, textures
  included), set by hand when the point is placed. It installs whatever that `install_id` names: today keys (`key.backpack`), one day anything
  (a plant, furniture); each new kind's behaviour is designed when it is needed.
- **Each viewer sees their own state.** Not installed: a hologram of the item where it will be once installed (the
  backpack hanging on the coatrack), blue and transparent, not a distorted digital one: the model drawn with its own
  textures through a hologram shader that tints them blue and makes them see-through. Installed, the model shows its
  own materials. In front of it, the requirements and the progress on each:

  ```
  Requirements:
      Backpack 0/1
      Thatch 0/5000
  ```
- **Items go in by letting go of them** while they intersect the point. Each one is used up. Once a requirement is
  full, the point refuses more of it and leaves the extra where it fell.
- **A currency requirement has an "Add [Currency]" button,** named from its id with each word capitalised
  (`currency.thatch` "Add Thatch", `currency.gold_coin` "Add Gold Coin"). It takes as much as it can towards the
  requirement, never leaving the player with less than the `installing_never_takes` config row.
- **A plant requirement** would read "Plant a [Plant name]"; how it is met is designed when one is needed.
- **Progress is kept between sessions,** per player, in `player_installed`.
- **Complete, it installs for good.** A `key.*` install writes `key.<name>` to `keys`: from then on the player has a
  backpack.
- **Installing fires an event from the `ItemPoint`** (`Installed`, and a static `AnyInstalled`), so other things can
  react: later, the warehouse shed hearing a hammer take a plank off its door, a crowbar opening it. `IsInstalled`
  answers for anything that arrives after the event.
- **Dev items and practice Thatch count, for the session only:** held in the client's memory, never sent to the
  database. An install they complete works for that session; the real contributions stay saved, the dev ones are
  gone next session (or on leaving and rejoining).

**The tables:**

| Table | Columns |
|---|---|
| `installable` | `install_id`, `requires_id`, `qty`: what an install needs, one row per requirement |
| `player_installed` | `somnium_id`, `install_id`, `requires_id`, `qty`: how much of it a player has put in |

```
installable
key.backpack  | item.backpack   | 1
key.backpack  | currency.thatch | 5000
key.warehouse | item.plank      | 10
key.warehouse | item.hammer     | 3
key.warehouse | currency.thatch | 20000
```

Ids and numbers there are examples, not decisions. Ids are scoped: `key.<name>`, `currency.<name>`.

## The warehouse

**Status (2026-12-08):** built and published 2026-12-08; tested in play mode against a local database with dev parts (planks off one by one, the crowbar wedge, the door opening, bays 1 and 2 at 5/100 and 10/500). Not yet in the loot pool.

- **As built:** `WarehouseShed` (two door planks, `DoorPoint`, `BayPoint`), `ItemPoint` holograms per requirement with `Progressed`, `InstallCost` (the bay formula, also in `Installs.cs`), items `Hammer`, `Plank`, `Crowbar` on the dev market. The interior is one cell larger than the bays: the next bay's cell, where the column stands. Bays count tiles, as before, so every other bay is an aisle rather than a shelf ([[warehouse-interior]]).

The warehouse goes into the loot pool first: its mechanics are nearly built. Its materials are items found on islands.

- **New items:** `item.hammer`, `item.plank` (wooden plank) and `item.crowbar`, each with a model.
- **Opening it is an install,** `key.warehouse`: 2 hammers, 1 crowbar, 15000 Thatch. Its item point stands in front of
  the shed door and shows a hologram where each item acts: a hammer on each of the two planks nailed across the door,
  the crowbar at the door's edge.
- **Each part shows as it goes in.** A hammer takes off the top plank, then the second hammer the other; its hologram
  goes with it. The crowbar can go in at any time and counts, but only wedges the door open a fraction once both
  planks are off. When everything is in, the key is granted and the door opens fully.
- **The key gives no bays.** Each bay is the install `warehouse.bay`, which is not a key: completing it adds 1 to the
  player's bays and starts the next bay from nothing.
- **Each bay costs more:** planks double and Thatch alternates ×5 and ×2.

  | Bay | 1 | 2 | 3 | 4 | 5 | 6 | 7 | … |
  |---|---|---|---|---|---|---|---|---|
  | Planks | 5 | 10 | 20 | 40 | 80 | 160 | 320 | doubling |
  | Thatch | 100 | 500 | 1000 | 5000 | 10000 | 50000 | 100000 | ×5, ×2 |

  Up to 110 bays. The reducer works the next bay's cost out from the player's bays and the base row in `installable`
  (5 planks, 100 Thatch); a formula in code for now, to be made scalable later (Vulps).
- **The bay point** floats inside the shed where the next bay goes: a column of horizontal planks, one per plank
  needed, as holograms. Each plank put in turns solid, filling the column from the bottom; when the bay completes,
  the shelf replaces the column.
- **`ItemPoint` holds a list of holograms,** each a model and the requirement it stands for, and raises an event for
  each part put in as well as `Installed`, so the shed can take a plank off when a hammer goes in.

## The fence

**Status (2026-12-13):** built (#82); first playtest found the heights wrong and the wrong item, both fixed; reducers
and the `plot_keys` view rehearsed on a local database.

- **A free Plot has no fence; a claimed one has a shin-high fence with no collider.** The fence is `Fence_4_Light` ×3
  in `Plot.prefab`; its authored height is the full height, and the low fence is `_lowShare` (0.3) of it.
- **The first fence upgrade is full wood, in three parts:** `key.fence_1_wood` (left), `key.fence_2_wood` (back),
  `key.fence_3_wood` (right), sides as seen from the gap looking in. The index is the side, not an order. Each is
  4 wooden planks (`item.plank`, the warehouse bay's plank) and 1000 Thatch; the whole fence is 12 planks and 3000
  Thatch.
- **A key like the backpack and the warehouse:** installed once for good, then every Plot the player holds shows it.
  A part makes its side full height and solid: players and seeds stop at it. The gap stays as it is.
- **Installing:** on the holder's own client only, each side not yet done shows an item point (a copy of
  `Prefabs_world/FencePoint`) with a plank hologram per plank: two rails in each of the side's two placement zones,
  at the full fence's height, each turning solid as a plank goes in; requirements and Add Thatch in front, and a drop
  zone the size of the side.
- **Everyone else sees it** through `plot_keys`, a public view of the keys of every Plot holder in the caller's
  instance. The holder's own client also counts a session install (dev planks, practice Thatch).
- **As built:** `Ownership/PlotFence` on `Plot.prefab` (`_sides` left, back, right; `_lowShare`; `_plankModel`
  `Plank_Model`); `ItemPoint.Configure` and per-hologram `_scales`; the six `installable` rows in `catalog.json`.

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
  - `Item`: whether it stacks. Scrolls are items too, and the SPS receiver: on the dev market and nothing else.
- **`buyable` (id, price, buy point weight) and `sellable` (id, price) are tables of their own,** because more than one
  scope can be bought or sold (Vulps). **`lootable` (id, socket weight) is a table too.** A row is the trait; no row,
  no trait. The buy point roll reads `buyable`, the socket roll reads `lootable`, so a scroll can never be sold or
  rolled.
- **`storable` and `dev_market` are flags** on each scope table, defaulting to false. The dev market shows exactly
  what `dev_market` marks.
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
  and which item, by `lootable`'s weights. Every client agrees and nothing is sent ([[procgen-islands]]).
- **Taken once** is a row per instance and socket, like an island buy point staying sold
  ([[persistence#SpacetimeDB|persistence → SpacetimeDB]]). The master spawns the item when the row says it is there
  (`WorldBridge.Spawn` is master-only).
- **Installing** is [[#Item points]].
- **Storable:** the warehouse and the backpack hold anything by its `ItemEntity` id.
- **The backpack's bubbles** are rows like the warehouse's, a player's bubble (0 to 8) holding an `ItemEntity` id, in a
  table of their own so the warehouse never sees them. Closing is the warehouse's store with nine boxes; opening is its
  take-out. The module deletes a player's rows when their Garden clears, with the `Plot` rows that end then.
