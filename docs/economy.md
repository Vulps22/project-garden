---
aliases:
  - "Economy"
  - "Thatch"
tags:
  - mechanic
  - game
---
# Economy

The currency is **Thatch**. Seeds are bought at buy points ([[shop]]) and produce is sold at the sell point; prices
per crop are in [[crops#Balance|crops → Balance]].

## Balances

**Status (2026-11-14):** moved to the database; built, compiles clean, untested in-world.

Thatch lives in the database and persists between sessions; only the database moves it, through the `buy` and `sell`
reducers ([[persistence#SpacetimeDB|persistence → SpacetimeDB]]). `EconomyManager` (on `SceneManager`) is a
read-only mirror of the `room_players` view: everyone connected in this room, with their Thatch. It redraws the
[[scoreboard]] and raises `PlayerBalanceChanged` for the local player. `GetLocalPlayer()` is null until the
database has answered.

## Starting balance

**Status (2026-11-14):** in the database.

A new player starts with the `starting_balance` row of the database's `Config` table, 10 today. Raising it for a
test changes every new player's start, so put it back afterwards.

## Upgrade bonus

**Status (2026-11-04):** built, compiles clean, untested in-world.

A grown upgrade (a `StandingPlant`: popcorn, Tulip, Moonflower) raises the **profit** of everything its Plot
grows, by its seed's `upgradeBonus` (per seed in [[crops#Balance|crops → Balance]]). Rarer upgrades give more. Each kind counts once per Plot; the
kinds add up (all three: +42%).

- **Profit, not sell value** (Vulps, 2026-11-04). A fruit pays its sell value plus bonus × (sell value − its share
  of the seed's price), the share being `buyPrice / fruitPerPlant`. On sell value the thin-margin pumpkin would
  have tripled its profit and caught up with exploring; on profit every crop gains in the same proportion.
- **Rounded up from the hundredth** (Vulps, 2026-11-04): the bonus is taken to two decimal places, then up to the
  next whole Thatch: 7.01 → 8, 7.001 → 7, 0.04 → 1, 0.004 → 0. No upgrade is under 1%, and no profit under 1, so the
  smallest bonus is +1.
- **Counted at the sale,** from the Plot the produce grew in: a fruit picked before the upgrade grew still gets it,
  and one sold after the upgrade is gone does not.
- **Networking.** A produce carries the Plot it grew in (`Produce.Init`'s `grownIn`, appended to its state sync),
  so the master that prices the sale knows it after a handover and after the fruit is picked. Each standing plant
  registers with its Plot on every client once it knows its Plot (`IPlotUpgrade`, `PlotStateManager.UpgradeBonus`);
  whether it is grown is read from the clock at the sale. Nothing new is sent.
- Buffs are not built ([[roadmap]], [[yggdrasil]]).

## Crop scale

**Status (2026-11-06):** decided by Vulps; built, compiles clean, untested in-world.

A buff multiplies a crop's size and its profit, in proportion to how much of its growing it spent under the buff.
Every crop grows at scale 1; a buffing seed has its own multiplier, and Yggdrasil's is 20–30×, the endgame, given its
rarity ([[yggdrasil]]).

- **Counted at the sale** (Vulps), like the upgrade bonus: the crop carries how much buff it took while it grew, and
  the sale works the value out from that and the upgrades.
- **On profit, with the upgrade bonus** (Vulps): `(profit + upgrade bonus) × scale`.
- **The fruit is drawn at its scale** (Vulps): a huge carrot that blocks your view is the fun of it.

- **The scale** (Vulps, 2026-11-05): `floor(1 + (multiplier − 1) × share)`, share being the fraction of its growing
  done under the buff. 10× for half its growing → 5.5 → 5×; none → 1×; all → 10×. Never less than no buff.
- **Its growing** runs from planting for a rooted crop, and from being borne for a bearing one, to ripe.
- **A sale pays** its price, plus the upgrade bonus, plus (profit + upgrade bonus) × (scale − 1), floored
  (`Produce.SellValue`).
- **Drawn at its scale, unfloored**, growing as it does (`Produce.CropScale`).

> [!info] Networking
> Each Plot keeps the buffs that have stood on it, on every client, after their source is gone
> (`PlotStateManager.SetBuff`/`BuffScale`). The master stamps a crop's scale when it ripens, so it outlives the buff, a
> handover and a late join: `Produce`'s state sync gained its growing start and the scale, appended.

## Selling

**Status (2026-09-13):** built and tested in-world.

A sell must be **accepted** by the master, not observed by it ([[principles]]). `SellPoint` knows nothing about
crops: it deals in `ItemEntity`, which owns the object's half of a sale (`SellValue`, `CanBeSold`, `SetPending`,
`Sell`), asking an `ISaleSource` on the item what only it knows ([[items]]). `SellableEntity` (designed in [[crops]] §2a)
was folded into it on 2026-12-07: any item may be sellable, and the database says which.

**Several sales at once** (built, untested in-world). Each sale carries its own seller and price, any number can
run at once, and a rejection touches only its own item. A repeat offer of an item already being sold is ignored.

**Things a sale gives back** go on the ground in front of the sell point. The sell point is barrels and
bags under a tent with no collider, so there is nowhere on it to put anything. `SellPoint._dropPoint` marks the spot;
`SellPoint` passes it to the item it sells as `ItemEntity.GivenBackAt`, set just before `Sold`. The weed bloom's
splif is the first user ([[weed]]).

## Item entities

**Status (2026-12-07):** built, untested in-world, not published ([[items#The tables|items → The tables]]).

- **One basic `ItemEntity` component** on everything that drops in the world: seeds, produce, the splif, scrolls and
  the rest. Scrolls and the SPS receiver are items that are neither sellable nor storable.
- **The sell point offers any `ItemEntity`** and only the `sell_item` reducer decides: it refuses an id with no
  `sellable` row, pays a crop the world's value within its bounds and anything else its price, and pays a dev item
  practice Thatch.
- **It carries an id field**: the item's id in the database.
- **A sell point accepts any `ItemEntity` the database marks sellable**, priced from the database. So seeds can be sold
  back, and a new sellable item is a database row, not a world update. The sell value of a bought seed must stay
  under its buy price, as [[crops#2a. `SellableEntity` — a trait, not an interface|crops → SellableEntity]] warned.
