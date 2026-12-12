---
tags:
  - process
---
# Cleanup backlog

Tasks that fell out of closing the open tabs (started 2026-12-12). Each was owned by a tab that closed or is closing;
none has a tab now. Top first. Open a tab for one when it is picked up, and note it on [[tabs]].

0. **Avatar copies at Garden Creator benches (HIGH, broken).** Build 13 in-world: nothing works, no giant on the
   island for players at the table, no mini on the table for players on the island (legs fade at the hips).
   All the work is on `feature/avatar-copies` in project-garden-creator (c98694a); its commit body has how it is
   meant to work, where it hooks into Somnium and the top suspects. Start from there, not from scratch.
1. **Bay cost curve.** A warehouse bay needs 5×2^(n−1) planks (bay 5 = 80, bay 8 = 640, bay 10 = 2560), so bays
   past about 8 are out of reach. Pick a gentler curve, then change the `warehouse.bay` install's cost. [[warehouse]], [[items]]
2. **Backpack mechanics.** The backpack and its item point exist; wearing it does not. Planned: worn on the body,
   a 3×3 grid, slots kept in the database, cleared with the Plot. Needs a design pass, then the build. [[items]]
3. **Creator bugs** (project-garden-creator): RockVolume can leave Save/Publish stuck if the table is cleared
   mid-check; `ClosestPoint` rejects runtime convex hulls in Somnium, so rock is undercounted; table buttons
   unresponsive and My Islands not showing (cause unknown).
4. **Plank lag, second suspect:** if the warehouse still lags after the hologram cap (`ItemPoint` draws at most 60),
   check loot spawning many networked planks near players (`LootKeeper`, plank weight 6). Needs the Player.log.
5. **Warehouse hiding, closed warehouse (to confirm in-world):** a player inside a warehouse should vanish for
   everyone else. Vulps suspects avatars do not vanish when the peer's warehouse is closed. Test with two players;
   if it reproduces, fix the hiding (fix a4cbed8, Somnium `RemoteAvatarHider` approach). [[warehouse]]
6. **Admin dashboard review.** `stdb/admin` (panel) and `stdb/spacetimedb/Admin.cs` were built (c9cf9f7) before
   most of the items work and were only patched along the way (b919b5c, ba4bd78, 4546af0, 9ba78d2). Check every view and action
   against the current schema, fix what drifted, and add what the new tables need. Rehearse on a local database. [[dev-tools]], [[tooling]]
