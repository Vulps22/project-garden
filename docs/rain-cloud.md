---
aliases:
  - "Rain Cloud"
  - "Rain cloud tree"
tags:
  - crop
---
# The rain cloud tree

A buffing seed (Vulps, 2026-11-30). Its tree grows clouds; a cloud let go over its holder's Plot rains on it and
buffs it.

## The design

**Status (2026-12-03):** built; compiles clean; prefabs in the scene; untested in-world; its database row added 2026-12-03.

- **The tree** bears **5 clouds**, bears them **once more** 30 s after they are picked (10 in all), then withers.
- **A cloud let go over a Plot its holder may use** (owner or accepted teammate) forms a **storm cloud** over the Plot:
  the sky's own clouds (`CloudGenerator`'s blobs, material, spawn height and fade-in), standing still, much denser (40
  blobs) and darker, but not black (Vulps). Rain falls from it to the Plot for **30 s**, buffing the Plot at **2×** (`buff_multiplier`, [[economy#Crop scale|economy → Crop scale]]):
  a crop grown wholly under it is worth twice as much, one half under it 1.5×. Then it breaks up as the sky's clouds do. The picked cloud (the tree's crop model) stays hidden where it was let go and goes with it.
- **Anywhere else it drops** like anything else and can be picked up again.
- **One cloud rains on a Plot at a time.** A second let go over a Plot already raining is greed: **lightning strikes one
  of the Plot's slots at random**, occupied or not. Whatever stands there, growing, grown or ripe, is gone: the whole
  plant, crack, flash, gone, whatever its kind or value. An empty slot just gets the strike, scorch and smoke. The
  second cloud is gone; the first rains on. A formed Yggdrasil holds no slot, so it is never struck.
- **Rarity**: `spawn_weight` 0.057, a little commoner than the Tulip (Vulps: tulip 10, rain cloud 7).
- **Price**: 150 Thatch; a cloud sells for nothing (`crop.rain_cloud` has no `sellable` row).

## How it works

- **`Seeds/RainCloudSeed`**: `rain_cloud`, `harvestCount` 2, `RainSeconds` 30.
- **`Plant_RainCloud`**: a `MultiHarvestPlant`, 5 sockets, `_regrowDelay` 30.
- **`Crops/RainCloud`** (a `Produce`): on release the releaser's client looks straight down for a Plot, checks
  `CanBeUsedBy`, and sends either *deploy* (the Plot and the start) or *strike* (the Plot, a random slot, where the cloud
  was). Every client applies it from those facts: the cloud's rain, its buff (`PlotStateManager.SetBuff`), or the strike
  (`Crops/Storm`). The master uproots what was struck, since only the master despawns plants, and the Plot's owner clears
  its slot row (`PlotStateManager.Done`). A late joiner is sent *deploy* again by whoever simulates the cloud.
- **Effects** are built in code at run time: the storm cloud (`CloudGenerator.BlobMesh` and its settings), rain and
  splash particles (`RainCloud_Rain`), the bolt (`RainCloud_Bolt`), smoke (`Weed_Smoke`), a scorch quad
  (`RainCloud_Scorch`), and `sounds/RainCloud/thunder.wav` (`rain_cloud_sounds.py`). The rain is silent (Vulps).
- **Model**: `Models/RainCloud/RainCloud.blender.py`: the seed, the tree and the picked cloud.
- **Selling under buffs**: `sell`'s cap now adds every buff's share (`1 + Σ(multiplier − 1)`) rather than taking the
  strongest, since rain and Yggdrasil can stand on one Plot together.
