---
aliases:
  - "Shop"
  - "Purchase flow"
tags:
  - mechanic
  - interaction
---
# Shop

How a seed is stocked and bought. The balance a purchase draws on is [[economy]]; the seed itself is [[crops]].

A shop stall is a **`BuyPoint`** with a **`Socket`** beneath it, on whichever clients have it loaded. The socket
holds the stock and knows nothing about money. The buy point holds and shows its stock, asks for more, and reports a
hand taking a seed. **`ShopKeeper`** (on `SceneManager`) is the master's half of every stall: it rolls, spawns,
sells and recycles **by stall id**, so the master never needs the stall loaded. `DispensingEntity` is the older
single-component shape for free items, kept because a dispenser stands in the scene and every master has it;
`PlotLeaseManager` uses it for deeds. A buy point holding a seed with a voiceover plays it to a player walking up:
[[tutorial#Seed voiceovers]].

## Stall ids

**Status (2026-11-01):** played alone in-world: the Garden's and the islands' stall ids resolve, island ones with
their seeded rarity. Multiplayer untested.

A `StallId` names a stall the same way on every client with nothing sent: **where** (an island's grid cell, or for a
Garden where it stands, in whole metres) and **which** (its index among the buy points on that island or Garden, in
hierarchy order). Garden 0's three stalls are `Garden 2,7 #0–2`. Not by sector: several of the 14 Gardens share one
([[towns]]). Island stalls get theirs from the cell `IslandField` records on the
island when it places it.

## What a stall sells

**Status (2026-11-14):** moved to the database ([[persistence#SpacetimeDB|persistence → SpacetimeDB]]); compiles clean, untested in-world.

- **The database's stall rows are the fact,** one per stall per instance (the instance: the middle of the Photon room
  name): the crop stocked, sold this cycle or not, pinned or not, the stall's rarity multiplier, its pose, and the
  network id of the seed the master spawned for it. Every client reads its own instance's rows through the
  `my_stalls` view; `ShopKeeper` mirrors them into the table every stall and seed reads.
- **A stall with no row registers itself** (`register_stall`), once its client has joined with its room. It sends its
  pose, its `_rarityMultiplier` and its pinned crop, since the master may not have the stall loaded. The first stall
  of an instance opens the instance and its restock timer.
- **The module rolls.** A pinned stall (an `_override`) always gets that crop; any other rolls among public crops,
  weighted by rarity and the multiplier (an island stall's is 1–100 from the world seed, skewed low: `1 + 99·u⁴`, so half
  are x7 or below). A crop with `spawn_weight` w under 1 weighs w × multiplier^(1 − w), so the rarer the crop the more a
  rare stall favours it. What that comes to across all island stalls is in [[crops#Balance|crops → Balance]].
- **The master stocks what the rows name.** For each unsold row with no seed it spawns that crop at the row's pose
  (`Seed.PlaceInShop`) and reports the seed's id (`stocked`). A row naming a seed the master cannot find (it went with
  a closed shop, or with a master that left) is emptied and stocked again. A crop whose behaviour says not now
  (`MayBeStocked`: Yggdrasil while one stands) is left until the next restock.
- **A seed that goes unsold** (`OnSeedGone`) makes the master empty its row, by seed as well as stall, so a late one
  never empties the next stock; the stall is stocked again.
- **A left-over seed ends itself** ([[playtest-2026-11-04]] items 7–8): one whose stall's row has moved on to a different
  seed despawns on the client simulating it, once nobody holds it (`Seed.CheckSuperseded`, `ShopKeeper.IsSuperseded`).
- **The sign** (`StallDisplay`, on the `BuyPoint` prefab) shows what is on the shelf: name, the crop's tagline in small
  italics, then `B:` buy price and `S:` sell value (`S: -` for something that is not sold). It follows the seed in the
  socket, so every client agrees; "Closed" while the database is not connected.
- **One sale per stall per cycle.** A sale marks the row sold until the next restock. A pinned stall (the Garden's
  carrot, turnip and pumpkin) is never sold out: its row's seed is cleared and the master spawns another.
- **The cycle is per instance** (`restock_seconds` in `Config`, 300; a change applies to instances opened after it). Each
  restock: every row's sold mark clears and every unpinned row rolls again; the old seeds are left over and end
  themselves.
- **The restock timer** (`RestockTimer`, on SceneManager): a button on the tablet's sidebar under World Spawn,
  "Restock 4:32", counting down to the instance's next restock from the `my_instance` view; "Restock --:--" until it
  arrives. Built through `TabletManager.AddQuickAction` ([[tablet#The sidebar|tablet → The sidebar]]). Pressing it does nothing.
- **Retired message ids** on SceneManager's messenger: 3-6 (request, taken, taken set, recycled), 11 (the clock) and 16-19
  (stocked, emptied, table, table request). Never reuse them.

## The purchase flow

**Status (2026-11-01):** reworked for `ShopKeeper` and sector authority; bought from alone in-world (carrots and
weed), multiplayer untested. The 2026-10-31 version was tested in-world.

Worth reading end to end before changing anything in the buy point. Nearly every step is there because the obvious
version was wrong.

1. **Stocking.** The master spawns a `Seed_` prefab at the stall's pose and tells it its stall id. Every client's
   stall sees it in the stock table and `Hold()`s it. Stock is **physical**, not kinematic; `ReturnableEntity` +
   `AlignableEntity` are armed with auto-recall **on every client**, so whichever client simulates it (a player in
   its sector, [[networking#Authority by sector|networking → Authority by sector]]) tidies a nudge. Collisions with
   the prop are ignored per collider pair (the socket sits inside the barrow mesh), done pairwise rather than by
   layer, because the physics collision matrix lives in `ProjectSettings` and **does not travel inside an exported
   asset bundle**.
2. **Grabbing.** `SingleHolderFilter` refuses if someone else holds it. Affordability is deliberately **not**
   checked here: an unaffordable seed is still grabbable, so the player gets something to feel rather than a seed
   that silently refuses to move.
3. **Leaving the socket.** `OnTriggerExit` **cannot be trusted**: Unity re-creates the PhysX actor when
   `isKinematic`, `detectCollisions` or a collider's `enabled` changes, and fires exits for everything it was
   overlapping with nothing having moved. `Socket.HasLeft()` checks the geometry before raising `Leaving`.
4. **Asking: `BuyPoint.TrySale`, the one way to buy** (2026-11-14). A VR hand asks when the held seed leaves the
   socket (`BuyPoint.OnLeaving`; only the holder knows its own hand is on it, `IsHeld` is local: see
   [[principles#^local-state|principles → local state]]). A 2D player asks by pressing F on the seed, before it is
   taken: a 2D hand turns a held item's colliders off, so the socket never sees it leave. Either way
   `Seed.RequestPurchase(buyerId)` names the buyer, so the master never waits on a grab or authority to know who is
   buying. Sent to all; every client remembers the ask in case the master changes. `done` answers bought, or a line for
   a notification: bought, a 2D seed moves into the hand; refused, a VR seed is recalled to the stall.
5. **Deciding.** `ShopKeeper.Resolve` on the master. A request for a seed the master does not list as that stall's
   stock is refused and logged, so the seed is never left in a hand unbought and unplantable. Then: a definition to
   price from? Then the buyer's client is asked to pay, and the database decides the money ([[persistence#SpacetimeDB|persistence → SpacetimeDB]]):
   paid, `Seed.Purchase()`, the stall is sold out until the next cycle (not a pinned one), and the master says the
   stall is emptied; unpaid ("Not enough Thatch") or no answer, shop state is restored on every client without
   charging anyone, and each client's stall recalls the seed **from where it stands** (`Socket.RecallHere`). The price
   comes from the **seed's** crop, so a cycle mid-sale never sells a carrot at pumpkin prices.
6. **Shoved out.** If the seed leaves and nobody holds it, a hand or another seed pushed it: not a sale. Auto-recall
   brings it back. Treating that as a sale handed out free seeds and restocked the stall, which is a
   straightforward way to print crops.
7. **After a sale.** The master's "emptied" takes the seed off the table on every client; each stall lets go of it. A
   pinned stall asks again at once; any other stays empty until the cycle reopens it.

Late joiners get the stock table and the sold-out list from the master ([[networking#Late-join sync|networking → Late-join sync]]).
