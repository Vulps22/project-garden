---
tags:
  - mechanic
  - game
  - design
---
# Warehouse interior: bigger on the inside

Design notes from the 2026-11-15 rubber-duck session. Extends [[warehouse]]. Storage is the next part of the SpacetimeDB migration, so this is what the build should aim at.

## Core idea

The outside is a **small shed** on the edge of a Garden, backing onto open space. Everyone sees the same fixed small shed. The **interior is local-only scenery**: only the owner's client renders it, so it can be as big as the slot count needs without anything extra going on the wire.

## Why not a separate far-off space

The world is open, procedural, and endless (islands spawn until integers break down), so there is nowhere "far away" to park a private interior. The interior is drawn in the empty void behind the shed instead.

## Local rendering and physics

- Interior visuals, colliders, floor, walls and roof are enabled **only on the owner's client**. Others never render or collide with them.
- The owner's networked avatar is **hidden for other players** while inside, so nobody outside sees someone walking about in empty space.
- Disabling renderers and colliders is just toggling objects already in the scene, so Fusion should not need to change anything. Somnium allows the world-side control needed.
- The owner's real position does move through the void behind the shed. Nothing else lives there, so nothing collides with them.
- **Size limit, not an exclusion zone:** the world already generates islands in cells. Work out how much space is left behind the shed before the Garden would cross its cell boundary, and cap the interior to less than that. The interior never leaves its own cell, so the generator needs no changes.

## Seeing in from outside (stencil doorway)

- A quad sits in the shed's door opening and writes a stencil value, with no colour.
- Interior shaders only draw where the stencil matches, so the big room shows through the door-shaped hole and nowhere else.
- The doorway must render before the interior objects (render queue order).
- The interior sits far enough back that the shed's own walls hide it from other angles.
- Stepping through flips the interior to draw normally, with no mask.
- The doorway view is **owner-only**, using the same per-viewer check as the open door in [[warehouse]]. Everyone else sees the derelict shed or an empty doorway.
- Somnium allows custom shaders and render pipeline settings (confirmed).
- The interior shell can be built with inverted normals (an inside-out box) as a cheap shell. The stencil still does the real hiding.

## Interior structure: a grid of tiles (decided 2026-11-15)

The interior is a grid of **1 m square cells, 3 m per storey** (3 m, not 2.5 m: the doorway is the deed hut's, 1.65 × 2.92 m), filled from a handful of tiles modelled in Blender.
Every tile is placed whole, **tiled, never scaled**, so the wood stays consistent.

- **Shelf tile:** 1 × 1 m of floor with shelving 0.5 m deep standing in the middle of the cell, 0.25 m clear either
  side. Along the row it holds **two columns of four boxes: 8 slots**.
- **Aisle tile:** 1 × 1 m of floor, nothing on it.
- **Wall tile:** 1 m wide, one storey (3 m) tall, placed on every exposed cell edge. No variants.
- **Floor edge tile:** a floor tile with a railing along one edge (a top rail on posts), for the open edge of an upper
  storey that does not cover the whole footprint.
- **Ladder tile:** its own tile, standing against a gallery's edge, with a **floor edge tile with a gap** in its
  railing where the ladder comes up.
- **Corner railing tile:** a floor tile railed on two adjacent edges, for a gallery's open corner.
- **Roof tile:** the braced timber roof of a 1700s/1800s pre-metal industrial warehouse, one cell across and a full
  3 m layer tall.
- **Shed shell and door** for the outside.

A row of shelf tiles, an aisle tile, another row of shelf tiles leaves **1.5 m from shelf to shelf** (0.25 + 1 + 0.25).
Growing in any direction means dropping in more tiles and moving the wall loop out.

**Shelf boxes:** a slot is a **0.5 m cube box, open front and back**, so a row of shelving is reachable from both of
its aisles. Four boxes stack to about 2.1 m with shelf thickness, under the 3 m storey, and the top box is still in
reach of a standing VR player. Columns stand side by side into rows of shelving:

```
 ___ ___ ___ ___
|   |   |   |   |
|---|---|---|---|
|   |   |   |   |
|---|---|---|---|
|   |   |   |   |
|---|---|---|---|
|   |   |   |   |
=================   floor
```

The tomato seed is the largest seed (0.41 m longest side), so every seed fits as it is. **Anything bigger shrinks to
fit its box** while stored (a pumpkin is 0.62 m, and buffed produce grows), and returns to its size when taken out.

**Sockets:** each shelf tile's sockets are appended when the tile is added, never inserted or reordered. This matches
the existing socket rule in [[warehouse]] (stored item = socket index), so no stored item ever shifts position.

## Layout (built 2026-11-17)

`WarehouseShed` (on `WarehouseShed.prefab`, in `GardenIsland.prefab` where `BuyZone/Fence (7)` stood) builds the
ground storey from the player row's `bays`, which counts **tiles**, not boxes.

- **The door is at the left end of the front wall** as you walk in: a plot stands 0.1 m to the shed's east, so the
  interior grows only west and back, over the void past the island's edge. 11 × 11 cells at most, walkway included.
- **A walkway runs along the front wall,** the door opening onto it; it is free, never counted.
- **Tiles count left to right** (door end to far end) up to 11 wide, then a new row back. Shelf runs go front to back
  on every other column (the first column is a shelf), so each new row lengthens every run by a tile.
- **The room is always a rectangle:** a row not yet full is made up with aisle tiles, which become shelves as tiles
  are added.
- **Only on its owner's client:** a player who holds the `warehouse` key (`keys`, read through `my_keys`) sees every
  shed open; the shed nearest them (within 40 m) builds their interior from their `bays`. Every other open shed shows a
  dark wall just inside its door. A lamp every three cells.
- **Only through the door** (2026-11-20): passing in front of the door or through its frame enters the warehouse; being
  anywhere else outside leaves it. Flying into the interior's space through a wall does nothing: no interior drawn, no
  interior colliders, not hidden from others; the player is in the open air behind the shed.
- **Drawing follows each camera, physics follows the body** (2026-11-17): a 2D player's camera stands behind their
  head, so whether the interior draws in full (and the shed's walls go) is decided per camera as it renders. The
  interior's colliders are on only while the player's body is inside or in the doorway, and the shed's sides and back
  only while it is outside, so nothing invisible stands in the air behind the shed.
- **The unlock (built 2026-11-17):** a key arriving while the player is here plays on their client only: the boards
  across the door fall and fade, then the door swings open, hinged on the side away from the plot, until it lies along the buy zone's fence. Found already held once their
  join commits, the shed is simply open; a key taken away shuts it again.
- **The doorway (built 2026-11-17):** a quad in the doorway marks the stencil (`GrowAGarden/WarehouseDoorMask`); the
  interior (`GrowAGarden/WarehouseInterior`, lit by its lamps and the sky's ambient, never the sun) draws only there,
  until the camera is inside. The mask is one-sided and drawn after the world, the interior after it, so the shed's own
  walls seen from behind keep the doorway unmarked. Both mask their depth prepass too, since URP's depth priming only accepts what the prepass
  drew. The shed is hollow below the eaves (`Warehouse.blender.py` drops every inward face), so through the door its own
  walls never hide the interior.
- **Hidden while inside (built 2026-11-19, untested with two players):** when the owner's body goes in or out of
  their interior, their client says so (`WarehousePresence`, SceneManager message id 29, said again to a joiner).
  Every other client turns off every renderer, collider and canvas under that player's rig and under their avatar,
  which Somnium keeps apart from the rig (`Avatar for Player [<nickname>] [<photon id>]`, found by the probe, 2026-11-20), (climbed from their body
  as far as no other player shares it), and on the way out turns back on exactly what it turned off. Nothing polls:
  if testing shows Somnium switching parts back on, that is answered with an event. The owner's own client hides nothing.
- **Not built yet:** upper storeys (so 110 bays at most for now). Storing and taking out: [[persistence#The warehouse table|persistence → The warehouse table]].

## Growth

1. Expand outward until a cap.
2. Then build **upward**: a new storey of tiles on top, **a row at a time, not a whole floor**. An upper storey that
   covers less than the one below is an open-plan gallery (a mezzanine): floor edge tiles rail its open side, and the
   space below it stays open to the roof.
3. Size comes from the player's slot count, so more space can be unlocked through warehouse upgrades or donations.

## Roof and floors

- **The roof is a layer of its own,** 3 m tall, always the layer above the highest storey of shelving, over the whole
  footprint.
- **Walls never shrink:** they run the full height of every storey over the whole footprint, whatever each storey
  covers, so a partial upper storey changes nothing outside it.
- Shelf and aisle tiles carry their own floor, so a storey's floor is the ceiling of the storey below: its underside is
  modelled as a ceiling. There is no separate ceiling piece and nothing swaps variant.
- A new storey is placed where the roof was, and the roof moves up one layer.

## Open questions

- The cap per storey before growth goes upward.
- Whether the Garden itself also gains unlockable space alongside the warehouse. This was floated as a possibility, not decided.
