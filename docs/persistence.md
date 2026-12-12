---
aliases:
  - "Persistence"
  - "Accounts"
tags:
  - mechanic
---
# Persistence

What a player keeps between sessions: today Thatch ([[economy]]); later the warehouse ([[warehouse]]). Kept by our
own backend, behind an opt-in account.

## The backend

**Status (2026-11-04):** prototype built and tested locally, not deployed; the world side not built.

- **`project-garden-backend`**, in `~/Documents/project-garden-backend`; its README has the API. TypeScript on
  `@vulps22/pathfinder`, the VPS's Postgres, Docker in `/opt/somnium/project-garden`, served at `garden.vulps.co.uk`
  behind Cloudflare. The world talks to it with `UnityWebRequest`.
- **It holds only a player's own data.** What other players see still travels by Fusion, the master loading a
  joiner's saved state into the networked state.
- **Each client writes its own progress:** once the master approves a Thatch change, the client reports it as a
  change with its own id, so a retry never counts twice and a change can never take the balance below zero. A token
  stops impersonation, not a player cheating on their own account.
- **No earning cap yet**, while seeds are still being added and rebalanced; anyone with the API can inflate their own
  balance until there is one.

## Accounts

**Status (2026-11-04):** decided by Vulps; built in the backend, not in the world.

- **Saving is opt-in.** A player who never asks for an account plays exactly as today, and loses nothing this session.
- **An account is keyed by Somnium id.** On first request the server assigns our own id to the Somnium id, and returns
  a bearer token (kept in `LocalStorage`) and a recovery code shown once. The account starts at the Thatch the client
  reports at that moment.
- **Recovery is the code alone.** The server hashes the requesting Somnium id, the id it assigned and the code, and
  compares; no passwords, so nothing a player reused elsewhere is ever stored. The code is long and random, attempts
  are rate-limited, and it is served over HTTPS.
- **The code is shown with each block's third character in a different colour** (`AB`**`C`**`DE-…`), so a player
  copying it can tell five characters from four at a glance.
- **A Somnium id is claimed by whoever asks first.** Any client can send any id, so someone could claim a player's
  before they do; that is fixed by hand on the server.

## SpacetimeDB

**Status (2026-11-14):** exploring as a replacement for the backend; proven in a test world, nothing built in this one.

**The plan.** Move what a master or a VPS holds today into a SpacetimeDB module, item by item, ruling each in or out:
BuyPoints (restock and stock), Economy (balances, an audit log), Islands (Island Creator uploads as JSON), Storage (the
[[warehouse]]), then gardens, live config, player progress, moderation, a remote error log and operations.

**Proven in the Dummy World** (`~/Documents/project-dummy-world`, its own SDK project and database, 2026-11-14):

- **No SDK.** Somnium compiles world scripts from source and refuses any DLL off its list, and reflection is banned. The
  world speaks SpacetimeDB's JSON protocol (`v1.json.spacetimedb`) itself, with websocket-sharp and Newtonsoft.Json,
  both allowed (`SpaceTimeDbClient`). Rows arrive as objects in the first snapshot and as arrays after it; table and
  reducer names are snake_case.
- **About 115 ms** a reducer round trip from the EU.
- **The identity holds.** The token kept in `LocalStorage` brings back the same identity on every rejoin.
- **Leaving an instance disconnects** at once (`client_disconnected`); scheduled reducers run with nobody connected.

**Instance key: the middle segment of the Photon room name** (`SessionInfo.Name`, `<salt>:<middle>:<world id>`),
unless Somnium names something better (asked of Shodah).

- Every created instance, public or private, gets a random GUID there.
- The world's permanent default instance is `default_custom_<world id>_<hash>` and keeps it, so an instance's rows are
  cleared when its last connection leaves.
- The first segment differs per instance and holds for its life: most likely a salt.
- The name says nothing about public or private.
- The room name arrives about 3 s after the database connects, so anything keyed by instance waits for it.

**BuyPoints (built 2026-11-14; tested in-world alone: registration by Garden and island cell, the restock timer, island buy points staying sold; two players untested; [[shop#What a buy point sells|shop → What a buy point sells]]).** Move as much off the master as the database can hold: fewer master switches,
less to carry over when one leaves.

- **Per instance:** every instance starts a fresh world, so each has its own row: its cycle number and next restock,
  advanced by a scheduled row of its own, made with the instance and deleted with it. The clock starts when the
  instance registers. It replaces the master's clock and message 11; the tablet's restock timer reads the row.
- **Buy point rows,** by instance and `BuyPointId`: the crop stocked, `sold_in_cycle`, and what the roll needs from the buy point
  (its rarity multiplier, its pinned crop). Pinned buy points are never sold out. They replace `ShopKeeper`'s table and
  messages 16 to 19.
- **The module rolls,** with each crop's weight in a crop table. A weight change reaches every instance at its next
  restock, so balance rolls out without an upload.
- **The master still spawns** the physical seed when a buy point's row changes (`WorldBridge.Spawn` is master-only).
  Spawning a buy point's seed only when a player is near waits for the buy point rework; today's works.
- **The purchase decision is Economy's;** a database the world cannot reach is the foundation's.
- **As built:** tables `instance`, `buy_point` and `restock_timer`; views `my_instance` and `my_buy_points`; reducers
  `register_buy_point`, `stocked`, `emptied`, the scheduled `restock`, and `buy(buy_point_id, item_net_id, item_id, room)`,
  which refuses a seed that is not the row's ("wrong seed"). A `buy_point` row names its stock by `item_id`
  (`seed.<name>`) and `item_net_id`. `restock_seconds` (300) in `Config` applies to instances opened
  after a change. The last connection out of a room deletes its instance, buy points and timer.

**The item tables (built 2026-12-07, not published; replace the `crop` table of 2026-11-14).** Every `ItemEntity`
id has a row in the table its scope names ([[items#The tables|items → The tables]]). All public. Columns, which the
world reads by position, each table ending with `created_at`, `updated_at`:

| Table | Columns |
|---|---|
| `seed` | `id` (`seed.<name>`), `display_name`, `tagline`, `description`, `plant_id`, `singleton`, `available`, `sent_to`, `storable`, `dev_market` |
| `plant` | `id` (`plant.<name>`), `crop_id` (empty when it bears nothing to sell), `growth_duration`, `ripen_duration`, `wither_duration`, `upgrade_bonus`, `buff_multiplier` |
| `crop` | `id` (`crop.<name>`), `display_name`, `storable`, `dev_market` |
| `item` | `id` (`item.<name>`), `display_name`, `key`, `stacks`, `storable`, `dev_market` |
| `buyable` | `id`, `price`, `spawn_weight`, `is_public` |
| `sellable` | `id`, `price` |
| `lootable` | `id`, `spawn_weight` (its share of the island socket roll) |
| `installable` | `key` (install and requirement), `install_id`, `requires_id`, `qty` |
| `player_installed` | `key` (player, install, requirement), `somnium_id`, `install_id`, `requires_id`, `qty`; private, read through `my_installed` |
| `dev_item` | `key` (instance and net id), `instance_id`, `net_id` |

- **The world keeps** behaviour, appearance and networking: the `SeedDefinition` subclasses, prefabs, pictures,
  voices, and `seedId`, `fruitPerPlant` and `harvestCount` in `Init()` (its models are built around them). A
  definition's ids are `seed.`, `plant.` and `crop.` + `seedId`.
- **`ItemCatalog`** joins each seed's `seed`, `buyable`, `plant` and `sellable` rows and applies them to its
  `SeedDefinition`: live ones register in `OnEnable`; `WorldManager`, `DeveloperMarket` and `TutorialPlatform`
  register the prefab definitions they hold. A change applies at once; `BuyPointDisplay` and the tutorial barrel
  re-show on `CatalogChanged`. It also knows which ids the dev market offers, and lists the `lootable` items in id
  order (`Loot`) so every client rolls a socket alike.
- **The database is the only source, so the world waits for it:** until a crop's row has arrived
  (`SeedDefinition.IsLoaded`) nothing stocks it, nothing is planted or sold ("Crops are still loading. Try again in a
  moment"), and growth, ripening and withering clocks hold at 0.
- **A buy point is closed while the database is not connected:** its sign reads "Closed" / "waiting for database
  connection" with no prices, and the master refuses a purchase there. A closed shop offers no stock: when the
  master loses the database it discards every unsold seed (as a cycle does, so sold-out marks clear too), holds every
  buy point's ask, and stocks them all once it reconnects. Crop values from an earlier connection stay
  in memory across instance changes (the assembly outlives them), so only a client that has never connected this
  session waits for the crop table before it plants, sells or grows.
- **A buy point stocks a crop only if `is_public`** and its behaviour allows it (`MayBeStocked`: Yggdrasil, one at a time).
- A duration changed live still moves crops already in the ground; the Gardens step stamps durations at planting.

**Economy (built 2026-11-14; tested in-world alone: buy, sell, a refused buy, the scoreboard; two players untested).** Thatch moves to the database, and with it every earning and spending.

- **How a purchase runs:** the master checks the seed and buy point as before, then sends the buyer a pay request
  (ShopKeeper messages 24-26). The buyer's client calls `buy(seed_id, room)`; the database checks the price from
  `crop` and the balance ("cannot afford" shows "Not enough Thatch"), takes it and writes `thatch_log`. The buyer
  tells the master paid or unpaid; paid completes the sale, unpaid or 5 s of silence puts the seed back.
- **How a sale runs:** the master takes the item as before, then asks the seller to collect. The seller's client calls
  `sell(seed_id, value, room)`; the value comes from the world (upgrades and buffs live in plots until the Gardens
  step) and must lie between the crop's `sell_value` and that times the largest `buff_multiplier` times one plus
  every `upgrade_bonus`. Paid announces the sale; unpaid or 5 s hands the item back. Only crops can be sold.
- **`thatch_log`** (private) records every change with the balance after it; a scheduled reducer deletes rows older
  than 30 days once a day.
- **The scoreboard** reads the `room_players` view: name and Thatch of everyone connected in the caller's room
  (`Login.room`, set by `join`, cleared on disconnect). `EconomyManager` is a read-only mirror of it.
- **Known gaps:** a buyer whose payment commits after the master has gone (or the seed has gone) is charged with no
  seed; the master logs it and `thatch_log` has the row, so it is refunded by hand. A master that arrives after a
  player has left no longer learns of them from the balances, so their plots wait until the Gardens step.

- **Clients ask, the database decides,** as an MMO's server would: "player wishes to buy the seed at this buy point",
  "player wishes to sell this crop". The module prices it from the crop table, saves the balance and answers yes or
  no; the synchronised balance updates every client.
- **A purchase names the buy point and the seed in hand.** If the seed is not what the buy point's row says, the database
  refuses ("Something went wonky. Seed updated. Please try again"), and the buy point swaps in the right one from its row.
  The buy point row stays the truth, and a stale seed in the world corrects itself.
- **A sale is taken on trust:** the produce lives in Fusion, so the database cannot see it is real. If forged sales
  ever become a problem (parked for cost): the player's row records what each hand carries (`carrying_slot_1`,
  `carrying_slot_2`) and where it came from, set on pick-up, and a sale must match a hand.
- **Everything a player owns is keyed by their Somnium id** ([[#Players and recovery]]).
- **An audit log** of every change: who, how much, why, which item, which instance, when. Kept 30 days, trimmed by a
  scheduled reducer.

**Islands (built 2026-11-20 on `persistence/islands`, untested in-world).** Island definitions live in the database as JSON, one row per island type: each
piece as an asset id with position, rotation and scale, and each buy point socket as position and rotation. The seed
decides where islands go, which sockets open and each buy point's rarity, the same for every instance with that seed;
what a buy point stocks is per instance.

- **A socket's front is its local +Z** (2026-11-30): the side of the `BuyPoint` a player reads (its labels face +Z);
  the barrel reaches 0.8 m towards -Z of the socket, the seed sitting 0.4 m in. Garden Creator's arrow points +Z. Every
  socket Garden Creator saved before then was aimed with a -Z arrow, so islands 4, 7–11 and 13–18 had each socket
  turned 180° about its own Y, in place, by SQL `UPDATE`; 1 and 2 (from Grow a Garden prefabs) were already right.

- **A session uses only islands published before it (2026-11-27, replacing "before the seed's midnight"):** every
  instance row has a `created_at` (made by the first `join` naming its room), and a session places the islands whose
  `published_at_ms` (last column, 0 while a draft from Garden Creator) is before it and not deleted before it. Existing
  rows were set to their upload time by a one-use reducer, then removed. Every client in the instance reads the same row, so they share a map; an island
  uploaded now appears in the next new session, so its creator can load a fresh instance and go looking for it at once.
  Instances on the same seed may now have different islands.
- **Islands are never edited, only deleted.** A delete stamps the row; seeds from the next midnight leave it out, and
  the row itself goes 48 hours after the delete, so sessions already using it outlive it (nobody grows that long).
- **Asset ids name prefabs the world ships,** not the database's: new islands from existing pieces need no upload, a
  new piece does. Pieces change rarely. They are shared, with the same ids, by Grow a Garden and the Island Creator.
- **The shared pieces are a package of plain prefabs,** embedded in both projects as Somnilux is: meshes, materials
  and prefabs, no scripts (a script outside a world's asmdef never uploads). A piece's id is its prefab's file name in
  the item id style (`rock.basalt_tall`), never renamed once an island uses it. Each world maps ids to prefabs with
  its own small catalog component, the only per-world code.
- **Built:** `island` (public: `island_id`, `name`, `category`, `definition`, `deleted_at_ms`, timestamps) and the
  scheduled `island_purge`; `delete_island` (Vulps only) stamps a row and schedules its removal 48 hours on.
  `Island_A` and `Island_B` were exported and imported with an upload time of 2026-11-01 (a one-use reducer, then
  removed), and their prefabs and map pictures deleted. `IslandField` reads the rows for its session (`my_instance`'s
  `created_at`), orders them by id, and builds each island from `IslandPieceCatalog` when its cell loads, with
  `Climbable` and its buy point sockets in the row's order. Building measured the same as instantiating the prefab
  (0.18 ms against 0.20 ms for the 14-rock island, Editor); should it cost frames in the client, it builds one rock a
  frame. With the database down there are no islands, only Gardens (accepted). The map shows a triangle scaled to the
  island's category until islands have pictures (later: generated on Vulps's server).
- **Uploading (written 2026-11-21, not published; tested on a throwaway database):** Garden Creator binds with `join`
  as Grow a Garden does (a first-timer gets a player row and starting Thatch), then calls
  `publish_island(category, definition)`. The uploader is the caller's player (`island.uploader`, last column, "" on the
  two imported islands), never a parameter; `name` is left "". Refused: a player with `can_create` false (`player`,
  last column, default true), a category other than `outcrop`, `island` or `landmark`, a definition that is not JSON or
  has no pieces, or a piece with no id (the module has no piece list). `delete_island` is Vulps's or the uploader's.
  `set_can_create(somnium_id, can_create)` is Vulps's. `my_creator_status` gives the caller `can_create` (true with no
  player row).
- **Drafts (written 2026-11-28, not published):** `save_island(island_id, category, definition)` saves a draft
  (`published_at_ms` 0, never placed): `island_id` 0 starts one, the caller's own draft is updated in place, the
  caller's own published island (never edited) gets a new draft row. `publish_draft(island_id, category, definition)`
  does the same with a non-zero id and publishes the resulting row now. Refused: no player, `can_create` false, a bad
  category, a definition that is not JSON or has a piece with no id, a definition with neither pieces nor sockets
  (the same for both; `publish_island` still needs pieces), or someone else's, deleted or missing island. `publish_island` stays until Garden Creator stops
  calling it.
- **Pieces:** `Assets/#User/IslandPieces/`, our own plain prefabs named by id: `rock.granite_01`–`14` and
  `rock.grassy_01`–`16` (from the Blinktool rocks the two islands and the Garden use; mossy is called grassy). The
  Garden prefab's rock formation uses them too (a grassy rock there has its collider off, as before). Every Blinktool rock
  gets one before the Island Creator, for variety.

**Storage (decided, not built).** The [[warehouse]] moves to the database; the account step goes, since every player
already has a row.

- **Storing and taking out are requests,** as buying and selling are: the item is despawned and its row written, or
  the row removed and the item spawned. Each client subscribes to its own warehouse only, so it is private, not just
  hidden. The unlock is a key (below), granted by the planting reducer.
- **Keys** (built 2026-11-17, on the database only): `keys`: `somnium_id` and `key` (with the timestamps every table has), one row per key a player holds (`warehouse`, and
  whatever else a player unlocks for good later). Having the row is having the unlock; nothing has to be planted to
  keep it. Only Vulps grants and revokes keys and sets bays (`grant_key`, `revoke_key`, `set_bays`, refused for any
  other Somnium id), from the Dev Market's Keys page; `dev_room_players` shows him everyone in his room with their
  bays and keys, and shows anyone else nothing. The game does not read keys yet, so no shed opens.
- **The unlock is per player,** teammates or not, and opens every Garden's warehouse.
- **An upgrade is registered to its owner's warehouse when it is planted** and stays there for good, if a slot is
  free. With none free, it is lost when its Garden expires. It cannot be pulled back mid-session.
- **Slots are a column on the player's row,** `warehouse_slots`. The number is not decided; it is a column from day
  one so upgrades to the warehouse, or donations, can raise it later.

**Gardens (built and tested in-world alone 2026-11-15: ownership, access, slots; singletons untested).** The master's plot state (`PlotLeaseManager`, `PlotStateManager`, messages 0 to 6)
moves to per-instance rows; the master still spawns plants and produce.

- **`Plot`:** id, owner, and whatever else the plot itself needs. **`PlotAccess`:** plot id, player identity, one row
  per player who may use it. Claiming, teammates and relinquishing are requests.
- **Planting and harvesting both need a `PlotAccess` row** for the sender. A plant request names the slot and the seed
  in hand; the module checks access and one seed, one plant. Harvesting checks access, ripeness and that it is not
  taken, which ends harvesting someone else's Garden.
- **A slot row stamps the crop's durations at planting,** so a live change to a crop never moves what is in the ground.
  Growth and ripeness stay on each client, as now: only where the numbers are held moves (2026-11-15). Harvesting
  checks access in the database; ripeness is the clients'.
- **The Plot's owner clears a slot** (`clear_slot`) when what stands in it is done: withered away, harvested for the
  last time, or uprooted. It is the owner's Plot, so the owner's client tells the database directly.
- **Singleton seeds** (Yggdrasil): every crop has `singleton` and `available` (true unless a singleton is out). Rolling
  a singleton for a buy point sets `available` false and `sent_to` to that instance, so no other instance can roll it.
  It is out until that instance ends, whatever happens to it there (sold or not, rerolled, discarded), and comes back
  only if it is not in a warehouse slot then; one in a warehouse stays out. Kept this simple on purpose: it rolls so
  rarely that nobody notices, and it is truly unique across all instances. To a player, their world simply never
  rolled it. This replaces `YggdrasilPlant.MayBePlanted`.
- **To do once the migration is finished:** a developer tool to override a buy point with a chosen seed in-game, so
  a singleton (Yggdrasil) can be tested. Untested until then; everything else here was tested in-world 2026-11-15.
- **Departures:** a cleanup row scheduled on disconnect frees the player's plots after the grace (180 s today),
  cancelled if the same identity reconnects first.
- **What lasts:** what is in a warehouse persists; upgrades are always in it, even while their seed is out in the
  world; everything else in the world goes with the instance.
- **A planted upgrade reserves its warehouse slot:** it cannot be taken out while its plant stands. To give up the
  reservation, a player puts another seed in that slot and holds it there for 3 s while the controller vibrates, under
  "Hold to replace <upgrade seed>". The replaced upgrade is not lost: it goes through the first-planted path again
  and reserves a new slot, if one is free.
- **Taking a seed out checks its type against the database.** An upgrade seed's row is marked taken until it
  returns, and cannot be taken out again meanwhile; this also covers upgrade seeds stored earlier in the same
  session. Any other seed's row is deleted.
- **A warehouse-spawned upgrade seed carries its warehouse row id.** Planted in someone else's Garden, the row
  transfers to the planter: out of the giver's warehouse, into the planter's by the first-planted path. Giving a seed
  away and reconnecting no longer leaves both players with one.

**Players and recovery (built 2026-11-14, untested in-world).** The Somnium id is trusted until something better
exists: about 100 players a month, no bad actors yet. It is the recovery key.

- **`Player`** (private): keyed by the Somnium id, the one thing about a player that never changes; it is the
  foreign key in every table a player owns. Name, Thatch (`starting_balance` from `Config` for a new player),
  `bays` (warehouse tiles; replaced `warehouse_slots` and `warehouse_unlocked` on 2026-11-17).
- **`Login`** (private): database identity → Somnium id, one row per identity, so a player on two PCs has two.
- **The identity only confirms who is asking.** Every reducer finds the caller through `Login` (`CallerOf`) and
  refuses an identity that has not joined.
- **Joining:** once connected and the local player is known, the world calls `join(somnium_id, name)`: the module
  finds that player or makes one and binds the caller's identity to it. A new PC or cleared storage just binds a new
  identity. A token is never sent back: the identity is the login, the binding moves.
- **Each client sees only its own row,** through the `my_player` view; `PersistenceBridge.LocalPlayer` holds it.
- **Changing the schema never wipes data.** A new table, a new reducer or view, or a new column at the end of a
  table with `[Default(...)]` publishes over live data. Anything else (renaming, removing, reordering or retyping a
  column) is a migration, planned with Vulps; `--delete-data` is never used without asking. The recipe, first used
  2026-11-17 for `player`, rehearsed on a throwaway database first: add `player_next` with the new columns and a
  one-use reducer that moves every row across and empties `player` (a table with rows cannot be dropped); publish
  with `player` gone and the code on `player_next`; add `player` back with the new columns and a reducer moving the
  rows home; publish with `player_next` gone. No row is lost and `created_at` is kept. New rows are added by a
  one-use reducer, removed once it has run, or inserted by hand; `Init` seeds nothing.
- **Tests and rehearsals run on a local database** (Vulps, 2026-12-08): `spacetime start`, then publish with
  `--no-config -s local <db>`; for play mode, point `SpaceTimeDbClient`'s host and database at it without saving the
  scene. Never a throwaway database on maincloud: creating and deleting them there costs money. Maincloud holds the
  live database and one persistent test database, `project-garden-test`, which the `playtest` world uses
  ([[multitasking#playtest|multitasking → playtest]]).
- **Every table carries `created_at` and `updated_at`,** for looking back at a player's history or dealing with a
  cheater. A new column goes at the very end of its table, with a default: the only change SpacetimeDB makes to a
  table with data in it without a migration. The world reads columns by position, so earlier ones never move.
- **The cost, accepted:** anyone who sends another player's Somnium id takes over their player. No recovery codes.

**Almanac (built 2026-11-20, untested in-world).** What a player has unlocked in the Almanac is the database's:
`almanac_entry` (private: `key`, `somnium_id`, `plant_id`, `planted`, `harvested`, `sold`, `best_sale`, timestamps),
read through `my_almanac`. **Only buying a crop's seed at a buy point creates its entry** (`buy`), so having the row is
having collected it; a Developer Market, warehouse or handed-over seed never unlocks anything. `plant` and `sell` count
on an entry there is, and `almanac_harvested` (the harvester's client: harvesting happens on the master) the same. Records
were reset: local copies do not count. The tutorial's *done* and the tips heard stay in local storage.

**Operations.** Maincloud's free tier: 2,500 TeV a month, no card on file. The Dummy World's test session used
0.063 TeV, roughly 0.00025 TeV a reducer call, so about 100 players a month use a fraction of a percent. Running out
means the database goes dark until the month resets, which the world already handles as unreachable.
First real reading (14 to 15 Nov 2026, testing alone with probes): 0.236 TeV, 64% table storage (about 3.5 TeV a
month at today's size, charged with nobody online), roughly 0.02 TeV a player-hour, bandwidth the costliest per byte.
That puts 100 players at about 1% of the free tier. To measure properly once the migration is finished: timed
sessions and events, with the dashboard read before and after. Vulps has plans
for that, much later. Schema migrations with real player data are planned when building.

**Developer access stays out of the database, for good.** Vulps's own id in the code, and the one-session grants he
makes in-world, are not touched by this migration or any other.

**Moderation (built 2026-11-20, untested in-world).** An uploaded island needs no approval: it enters the next seed.

- **Report island,** in settings: "Stand on the island you want to report and press Continue".
- **A reported island stops rendering at once,** in every instance: the row is marked reported, and every client,
  subscribed to the island table, hides it on the spot. Placement is untouched: the seed still places it, so no other
  island moves, and a gap is left where it stood. A seed's map never changes.
- **Vulps is notified on joining:** "There are reported islands in need of your review". How a review works is
  undecided and out of scope.
- **Built:** `island.reported` (last column, default false); `report_island` (any player who has joined). Settings → Report
  island asks first, then reports the island under the player's feet. `IslandField` leaves a reported island's cell
  empty and the map leaves it out; the seed's placement is untouched. Vulps's client says so once a session.

**Live config (built 2026-11-14, untested in-world).** World settings that are not a crop's live in a key/value
`Config` table (public), one row per setting; code casts each value to the type it expects (`ConfigLong` in the
module, `PersistenceBridge.Config`/`ConfigLong` in the world). Today only
`starting_balance` = 10.

**The client (built 2026-11-14, compiles clean, untested in-world).** The module lives in `stdb/` (database
`project-garden-0il6w`; run `spacetime` from inside `stdb/`). World code reaches it only through
`Persistence/PersistenceBridge`; `SpaceTimeDbClient` and `PersistenceStatus` sit on `SceneManager`. The token is kept
through `StorageBridge`.

**Gardens, ownership and access (built 2026-11-14, untested in-world; [[plot-ownership#On the database|plot-ownership → On the database]]).**
`plot`, `plot_access` and the scheduled `plot_release`, each tied to its instance; claims and teammate changes from
the acting client; harvesting needs access. Slots (2026-11-15): `plant_slot`, one row per planted slot per instance,
read through `my_plant_slots`; `plant` from the planter's client, `clear_slot` from the owner's; freeing a Plot or
closing an instance deletes its slots. Crops gained `singleton`, `available` and `sent_to` (Yggdrasil set by hand).
Reducers probed live: refusals, one seed one plant, teammates planting, clearing, singleton out and back.

**An unreachable database (decided, built 2026-11-14, untested in-world).** The world still loads. While it cannot connect, a notification
([[notifier]]) shows for 50 s every minute: "Database unreachable. Ping vulps22 on Discord for support", with retries
running between them; on connecting, "Connected!" replaces it. After the migration, world load events move onto a
`PersistenceConnected` event on the `PersistenceBridge`, the world's one door to the SpacetimeDB client.

**Spoofing (on hold).** The identity cannot be forged; the Somnium id a client reports can.

- Key everything by identity; the Somnium id is a label, claimed by the first identity to report it ([[#Accounts]]).
- A recovery code moves an id to a new identity; an admin reducer fixes squatting.
- Every reducer checks the sender owns what it touches; instance calls need the room name, which only its players have.
- The real fix for first claims is anything signed from Somnium (a token, OIDC, a presence API), also asked of Shodah.
- Cheating on one's own account is the Economy item's problem: server-side caps, prices and cooldowns.

**Open:** two players across instances; the Logger's room line prints only on a client's first load.

## The warehouse table

**Status (2026-11-17):** built, published (data kept), compiles clean; untested in-world.

`warehouse` (private): `key` (`somnium_id|socket`), `somnium_id`, `socket`, `item_id`, `created_at`, `updated_at`. One
item per shelf box, the item by its stable id. A socket is `bay × 8 + box`: bays count left to right up to 11 wide,
then row by row, so a bay's number never changes as the warehouse grows; shelving stands on every other column from
the first (`WarehouseShed`). `store(socket, item_id)` needs the `warehouse` key, a box on one of the caller's shelves
and a free box; `take(socket)` frees one. Each client reads its own rows through `my_warehouse`.

- **Storing:** a bought seed let go inside a box (VR; `WarehouseShed` hears `Seed.LocalReleased`, nothing is stored
  while held) or handed to it with F (2D, `IItemReceiver`) calls `store`; once
  it commits, the seed leaves every hand and is despawned (`ShelfBox`).
- **Showing:** `WarehouseShed` shows each row on its box as scenery (the prefab's meshes only, found by item id among
  the registered network prefabs, shrunk to fit 0.45 m), only while the camera is inside, so in any instance the same
  seed is on the same box.
- **Taking out:** a shown item is grabbable (a VR hand, or F in 2D: `StoredItem`). Grabbing it calls `take`; once
  committed, the owner's client asks the master (`WarehouseCourier`, SceneManager message ids 27-28) to spawn one of
  that kind at the hand, a seed already the owner's, and the hand moves onto it. If none arrives within 6 s, `store`
  puts it back in its box. The master trusts the ask (the rows are private), as with the rest of the Somnium-id trust.
- **Planted upgrades are saved (2026-11-19, simpler than the reservation design, not ruling it out):** when a
  session clears a player's slots (their grace runs out, or the last connection closes the instance), each planted
  upgrade seed (a crop with an `upgrade_bonus`: popcorn, Tulip, Moonflower) goes into its planter's
  warehouse on the lowest free box (`SaveUpgrades`). Accepted losses: upgrade seeds never planted or stored, and one
  whose planter has no warehouse key or no free box. Relinquishing a Plot does not save them. No client change.
- **Not built yet:** upgrades reserving their box, seeds marked taken while out, transfers between warehouses,
  singletons staying out; stored items are not seen through the doorway from outside.

## The backpack table

**Status (2026-12-12):** built (#54), rehearsed on a local database; not published, untested in-world.

`backpack` (private): `key` (`somnium_id|instance|slot`), `somnium_id`, `instance_id`, `slot`, `item_id`, `scale`,
`created_at`, `updated_at`. One item per bubble; a slot is `row × side + column`, side 3, 4 or 5 by the bags installed
(`key.backpack`, `.2`, `.3`, each refused until the one before is in). `backpack_put(slot, item_id, scale, net_id)`
refuses no bag, a slot past the grid, a dev item, an unstorable id, a singleton or upgrade seed, a taken bubble or a
scale not above 0; `backpack_take(slot)` frees one. Each client reads its own rows in its instance through
`my_backpack`. `release_player` deletes the player's rows for that instance with their Plots, so a player starts with
an empty backpack in another instance. Client: [[items#The backpack]].

**Item ids exist** (2026-11-05): `Interaction/ItemEntity` (`ItemIdentity` until 2026-12-07), a field typed on every carryable prefab (Vulps): `seed.<crop>`,
`crop.<crop>` (crop as in `SeedDefinition.seedId`, e.g. `seed.tulip`) and `item.<name>` (`item.deed`,
`item.blank_scroll`, `item.splif`, `item.grow_wand`, `item.sps_receiver`). Never change one once players have stored it.
The stock table already carries them, so the buy point and the master check a seed is the kind they expect ([[shop]]).
