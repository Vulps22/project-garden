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
| Pipeline repo setup | Build [[multitasking]]: gitignore, merge drivers, GitHub settings, build number, worktrees, playtest | Started 2026-12-12 | Vulps: branch protection, moving `main` up, stale branches |

No other tabs open here. The next world upload's tests (items, loot, warehouse, the bug fixes, practice Thatch) are in
[[todolist]]; work left by closed tabs is in [[cleanup-backlog]].

## project-garden-creator (branch `main`)

| Tab | Task | State | Waits on |
|---|---|---|---|
| Avatar island | Giant/mini avatar copies at benches | **Uncommitted**, uploaded as build 13 | Vulps: rejoin on build 13 and check |
| Island box scale | True-to-size core blocks and build zones | **Uncommitted** | Vulps: check sizes in Unity (TableScale nearer 1/150?) |
| Island decor ideas | Decorative pieces, discussion | Talk only | Vulps: rope behaviour, model source, decorative vs walkable |
| Cave detection | Detecting island zones, discussion | Talk only | Vulps: zone = placed box? overlaps? at Publish or live? |
| Project docs overview | Read-only info hub | Done | Keep as info hub |

Avatar island and Island box scale both edit `BuildZone.cs` and `Bench.prefab`: commit them together, in one pass.

## Wanted, no tab yet

See [[cleanup-backlog]].
