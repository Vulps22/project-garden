---
aliases:
  - "To do"
tags:
  - tracking
---
# To do

One line per piece of work, pointing to the doc that holds everything about it. Notes and design live in the topic
docs, never here; an item is removed once it is done. Milestones are in [[roadmap]].

## Before any non-test upload

- [x] **Remove the demo warehouse** (2026-12-04): `DemoWarehouse` removed and published; every key, bay and stored item deleted on maincloud. [[persistence]]

- [ ] **Remove `ScreenStandIn`** once screens near you only works: it hides every screen but world spawn's behind a notice. [[popcorn]]
- [ ] **Screens near you only:** ask Dene how Base Reality keeps far video players from playing locally, then close far and sunk screens' media. [[towns]]
- [ ] **Towns:** fly the three towns and claim, plant and sell in an outer Garden; 14 video players; popcorn screen and Moonflower dome there; music switching between screens. [[towns]]
- [ ] `EconomyManager._startingBalance` is 10. [[economy]]
- [ ] `TutorialManager._rememberProgress` and `TipNarrator._rememberProgress` are on (each logs a WARN at startup when off). [[tutorial]]

## Cleanup
- [ ] **Sector crossing spike (out of scope for the islands branch, 2026-11-20):** crossing into a sector cost 74 ms once (`SLOW SectorManager`), from `IslandField` loading every island touching the new sector. Chosen fix: a loose (Sector-rule) object is simulated by a player who has its island loaded, not the lowest id in its sector (`AuthorityController`); then `IslandField` loads by draw distance only and drops whole-sector loading. [[networking#Authority by sector|networking → Authority by sector]]
- [ ] **Walking lag (2026-11-17):** a line in the spawn Garden spikes frames; `SLOW`/`SPIKE`/`Build` timing lines added to find it. Fix it first, then trim the logs. [[testing]]
- [ ] **Log cleanup, after the lag:** `Player.log` is far too spammy and partly redundant (`GROUNDED` twice a second, `ApplyRestoreToShop` per register, per-grab lines); cut it down, and take out the lag tracing once the lag is fixed. [[conventions]]
- [ ] **Event driven, phase 1 (built, untested):** `PlayerTracker` samples position once and raises events; sectors, islands, the Gardens' bubbles (drawing is now Unity's LODGroups, rescaled by Draw Distance), the screen ARS listens to, earshot, the dome's night, the world floor, authority by sector (message id 14) and the stranded check now run on events. Test: move items between sectors with two players, fall out of the world, drop something into the void, walk in and out of a dome. [[principles]] [[networking]]
- [ ] **Event driven, phase 2 (built, untested):** the master owns the stock table (ids 16–19); buy points listen to their own buy point; purchases decide on the grab event; seeds and produce ask for their state on spawn; `ReportLooseState` gone. Test with two players: buy at a pinned and an unpinned buy point, a late joiner sees every buy point stocked, a restock cycle with a peer watching, a Developer Market fruit arrives ripe on the other client, no "already stocked" or "not its buy point's stock" lines in anyone's log. [[shop]]
- [ ] **Event driven, phase 3:** the tablet (lookups, new-tablet checks, `MapOverlay`). [[principles]]
- [ ] **Event driven, phase 4:** a second audit of the rest (flight/climb device scans, `ButtonProbe`, `TripManager` re-melt, `SettingsPanel`, `ScreenStandIn`, per-frame state checks without timers). [[principles]]

- [ ] **Next:** work through every report from the 2026-11-04 playtest in one pass. [[playtest-2026-11-04]]
- [ ] **Rebalance (built, untested):** pumpkin sells 75, island finds pay more the rarer they are, rare seeds cost more, island buy points lean common. Test: an island trip turns up mostly carrot, tomato, turnip and pumpkin; the Almanac's tiers read sensibly; a grown tomato and corn pay back well. [[crops#Balance|crops → Balance]]
- [ ] **Upgrade bonus (built, untested):** grow a popcorn in your Plot and sell a carrot from that Plot: 15 → 16 (prices round up); a corn cob 55 → 58. With all three upgrades a pumpkin sells for 82, a corn cob for 74, a weed bloom for 190. [[economy#Upgrade bonus|economy → Upgrade bonus]]
- [ ] **Thatch persists between sessions:** backend prototype built (untested deployed); next deploy it, then the world side: account prompt, reporting approved changes, loading a joiner's balance. [[persistence]]
- [ ] **Thatch sinks:** choose from the ranked list. [[thatch-sinks]]
- [ ] **Item entities (published 2026-12-07, untested):** two players, after the reset: balances start at starting_balance; buy at a pinned and an unpinned buy point; plant, harvest and sell a carrot; a buffed crop sells above base; the tulip is stocked and plants; a dev seed pays practice Thatch and stays out of the Almanac; a scroll at the sell point is refused by the database; the islands are all still there. [[items#The tables|items → The tables]]
- [ ] **Loot (published 2026-12-08, untested):** after the next upload, fly the islands: some sockets hold a hammer, plank, crowbar or backpack instead of a buy point, floating; taking one takes it off; it does not come back after a rejoin to the same instance. [[items#The design|items → The design]]
- [ ] **Warehouse from items (published 2026-12-08, untested):** after the next upload: drop a hammer on the door (top plank falls), the second (the other), the crowbar (the door wedges), Add Thatch to 15000 (the door opens, `keys` has `key.warehouse`); inside, the plank column stands in the next cell, 5 planks and 100 Thatch build bay 1, then 10 and 500. [[items#The warehouse|items → The warehouse]]
- [ ] **Item points (published 2026-12-08, untested):** after the next upload, two players: the backpack hologram in a hut with "Backpack 0/1, Thatch 0/5000"; Add Thatch stops at 10 Thatch; a dev backpack installs for the session only and is gone after a rejoin; once loot exists, a real backpack installs for good and the other player still sees their own hologram. [[items#Item points|items → Item points]]
- [ ] **Paid seed kept on restock (built, untested, #58):** as a non-master on desktop, buy at a Garden 2,7 buy point: the seed comes to your hand, no "which is no longer in the shop" in the log, the buy point restocks within a few seconds. [[shop]]
- [ ] **Plank holograms capped (built, untested, #58):** a player with 20+ bays enters the warehouse: no hang, at most 60 planks shown, filling in as planks are added. [[items#The warehouse|items → The warehouse]]
- [ ] **Take-off with wearables (built, untested, #58):** wear the face wearables, jump, arms out: `TakeOffOn` then `SetFlying airborne` in the log; on a fail the log names the collider (`arms out but touching ...`). [[flight]]
- [ ] **Items** (planning): sockets roll a buy point, an item or nothing; items installed in the hut grant keys; the backpack first. [[items]]
- [ ] **Remove the grow wand** (`item.grow_wand`): it is broken. [[items]]
- [ ] **Home seeds in the database:** the Garden's pinned crops become a database setting instead of each buy point's `_override`, and `Roll` skips them on islands (the 2026-12-06 prices assume it). [[shop]] [[crops#Balance|crops → Balance]]
- [ ] Deeds are part of the Garden, hidden while claimed (built, untested). Test in [[plot-ownership#The deed is part of the Garden|plot-ownership → The deed is part of the Garden]].
- [ ] **Left-over seeds end themselves; item ids** (built, untested): with the host at the Garden, wait out a restock cycle on an island, then buy from its buy points: every sign matches its seed, every seed bought plants, and `CheckSuperseded … ending it` lines appear in the log of whoever was on the island. [[shop]]
- [ ] **Large messages are split** (built, untested): a joiner's buy points show their stock and no "payload is too large" line appears in the master's log; the economy's ids moved off 1–2, which clashed with the world seed and sectors (no "seed 0 ignored" warning, no exception on a join). [[networking#Messaging|networking → Messaging]]
- [ ] Handover gaps built, untested. Test with three players: the second leaves and rejoins (board filled); the master leaves with a tomato half-picked and a carrot in the ground (the plant re-bears, pulling the carrot frees its slot, balances kept, pinned buy points stay stocked); a seed left on an empty island is still there for a joiner; the master leaves while someone holds a seed just taken from a buy point (it is bought or refused, not stuck) and while someone sells (they are paid once). [[networking#Handover gaps|networking → Handover gaps]]
- [ ] One seed grew two plants in neighbouring slots: the master now accepts each seed once (built, untested). [[plot-ownership#One seed, one plant|plot-ownership → One seed, one plant]]
- [ ] Flight with a seed in each hand (built, untested): fly home from an island carrying two seeds; flight starts from standing and does not land mid-air; grabbing, planting and selling still work with carryables on `PhysicalObject`. [[flight#What counts as ground|flight → What counts as ground]]
- [ ] Held items bounced for other players: proxies are now kinematic and a held item is left to XRI (built, untested). Test: two players, each watches the other hold and drop a seed. [[networking#Fusion 2.1|networking → Fusion 2.1]]
- [ ] Missing script in CM's `Networked Script Enable Object Example.prefab`: Vulps's call. [[community-modules]]
- [ ] The scroll dispenser (`DispensingEntity`) re-broadcasts three times after spawning: replace with the spawn-time state request seeds use (event-driven phase 4). [[networking#Late-join sync|networking → Late-join sync]]
- [ ] 13 materials converted to URP by hand live in untracked asset packages; a fresh clone gets magenta. [[packaging]]

## Crops

- [ ] Growth pivots: a `ScalePivot` per crop prefab. [[crops#Growth pivots|crops → Growth pivots]]
- [ ] Roll a plant's stats (`HarvestCount`, value, size), perhaps from the buy point's rarity. [[crops]]
- [ ] **Fun seeds in the buy points (untested there):** buy popcorn, a Moonflower and a Tulip from a buy point and grow each. [[fun-seeds]]
- [ ] **Yggdrasil (built, untested):** from the Developer Market, plant it and watch the rune fountain swell as the sapling grows (not with the wand, which skips it), then watch the stream build the tree to the rumble; the slot frees; climb it and stand on the canopy; grow a carrot under it and sell (20× for a whole growing); a second won't plant; claim the Plot again after its owner leaves, or wait out the 30 minutes, and watch it fall. Then set the sapling's growth time and the multiplier. [[yggdrasil]] [[economy#Crop scale|economy → Crop scale]]
- [ ] Seed ideas: GitHub issue #47. A `PlantableEntity` (planting a sword to grow an auto-harvester) is an idea, not a plan.

## Tablet

- [ ] The Almanac: try it in-world (silhouettes, collecting from a buy point, the record, the buy point count). [[almanac]]
- [ ] Developer access: grant and take it from someone in-world. [[dev-tools]]
- [x] Video controls were a sliver because the player was squashed from load; fixed by squashing only the picture (2026-11-02), confirmed in-world. [[popcorn]]
- [x] Developer Market tried in-world and working (2026-11-02). [[dev-tools]]
- [x] AudioProbe read and removed 2026-11-02: world sounds go to Ambience in MainMixer; copying the group onto a runtime source works ([[tablet#Settings|tablet → Settings]]).
- [ ] Remove `TabletProbe` when Vulps says (it now runs only for the developer as master). The tablet is documented in [[tablet]].
- [ ] Restock timer: check it sits under World Spawn without pushing the sidebar out of shape, and agrees between two players and after the master leaves. [[shop]]
- [ ] Notifier: a toast and chime when someone joins; silent within 5 s; Show Notifications off silences it.; "Something is ready to harvest" when your crop ripens; "You have been given Developer Access" when granted; toasts now last 3 s. [[notifier]]
- [ ] Change instance from inside the world: do the apps, the timer and World Settings come back? Send the log either way. [[tablet]]
- [ ] Plant a seed someone else bought (handed over, or from the Developer Market) in your own Plot. [[plot-ownership]]
- [ ] Notify Everyone from Settings → World → Developer: reaches another player and yourself; the keyboard fits the panel. [[dev-tools]]
- [ ] Frame time benchmark: does a PERF line appear every minute, does the first say whether CPU/GPU timing is available, and record a day and a night baseline in the same spot. [[testing]]
- [ ] Grow Wand: touch a seedling's soil, a grown bearing plant, a carrot in the ground; does a second player see it grow? [[dev-tools]]
- [ ] Tutorial: join as a new player and walk all ten steps (smoke, glow, panel, the carrot growing, the tablet step, the seed loop, T pose then jump to the spawn); Skip and Repeat from Settings → World; does the hut's fire crackle follow your volume? [[tutorial]]
- [ ] Flight rework (not yet): a jump to take off unless already falling, and thresholds that follow the player's size; log the size signals first. [[flight]]
- [ ] 2D flight in PC mode: does the body move now (or does the `PlaceLocalBody()` line say what holds it)? Double jump takes off into a hover; W flies, S brakes to a hover; a jump boosts, a double jump ends flight; the camera pitches and steers; touching ground lands. [[flight]]
- [ ] 2D climbing in PC mode: walk into island rock (grabs after a moment, not when brushing past or on a slope), climb up, across and down, top out onto a ledge, jump off; does the jump off start a flight (it should not)? [[climbing]]
- [ ] 2D tablet: in PC mode, press Tab: do the Almanac, Settings → World and (Vulps) Dev Market show? Send the log:
  `FindAnywhere() 'TabletBridge'` says where the tablet was found; `Probe() 'TabletProbe' — #n` lines say what is in it. [[2d-players]]
- [ ] 2D interface in PC mode: look at things in reach: blue highlight and "Press F to …"; Grab, Buy (seed leaves the buy point and
  is paid for), Harvest, Drop; items sit above the head (and another player sees them there); the two HUD squares show
  their tiles; 1 and 2 select; both hands full says so as a toast at the top of the screen; Sell sells the selected one only
  and selects the other; Claim at the hut with the deed; Plant on the dirt looked at (the beam marks the slot); Z eats a
  bloom, Z puts a splif to the mouth (a puff every 5 s) and Z again puts it back; an in-world settings button says
  "Use"; the Dev Market's click puts the item in front. [[2d-players]]
- [ ] Planting beam in VR: a held seed over dirt shows a beam to the nearest free slot; letting go plants there; none
  over the path. [[planting-beam]]
- [ ] 2D tutorial: every step completes with F, Tab and a double jump, with the recorded lines playing. [[tutorial#2D players]]

## Changelog

- [ ] A changelog on the hut: it fetches the repo's `latest` GitHub release and shows that release's description. Not designed yet.

## Parked

- [ ] Flight sinks on some launches; cancelling the pull made it rubber-band. Waiting on the Somnium team.
  [[flight#Falling with grace, 2026-11-01|flight → Falling with grace]]

- [ ] Procgen islands phase 2: more island prefabs. [[procgen-islands]]
