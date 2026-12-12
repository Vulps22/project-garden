---
tags:
  - process
---
# Tabs

The coordinator's board: every open agent tab in `project-garden` and `project-garden-creator`, what it does and
what it waits on. Kept by the coordinator tab; last updated 2026-12-12.

## project-garden (branch `feature/item-entity-refactor`)

Uncommitted outside any tab: `Logger.cs` (Vulps's upload builds). The Fractured Isles rename is committed (9360e08).

| Tab | Task | State | Waits on |
|---|---|---|---|
| Playtest world and DB | Finish [[multitasking]]: test world 10430, maincloud test database, docs | Started 2026-12-12 (pipeline phases 1–3 done by the closed Pipeline repo setup tab) | Vulps: push and `main` |

No other tabs open here. The next world upload's tests (items, loot, warehouse, the bug fixes, practice Thatch) are in
[[todolist]]; work left by closed tabs is in [[cleanup-backlog]].

## project-garden-creator (branch `main`)

| Tab | Task | State | Waits on |
|---|---|---|---|
| Island decor ideas | Decorative pieces, discussion | Talk only | Vulps: rope behaviour, model source, decorative vs walkable |
| Cave detection | Detecting island zones, discussion | Talk only | Vulps: zone = placed box? overlaps? at Publish or live? |

## Wanted, no tab yet

See [[cleanup-backlog]].
