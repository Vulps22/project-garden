---
tags:
  - process
---
# Tabs

The coordinator's board: every open agent tab in `project-garden` and `project-garden-creator`, what it does and
what it waits on. Kept by the coordinator tab; last updated 2026-12-12.

## project-garden (branch `main`)

Uncommitted outside any tab: `Logger.cs` (Vulps's upload builds). The Fractured Isles rename is committed (9360e08).

No tabs open here besides the coordinator. The pipeline in [[multitasking]] is built: worktrees, compile check, `playtest` on test world 14030 with database `project-garden-test`. The next world upload's tests (items, loot, warehouse, the bug fixes, practice Thatch) are in
[[todolist]]; work left by closed tabs is in [[cleanup-backlog]].

## project-garden-creator (branch `main`)

| Tab | Task | State | Waits on |
|---|---|---|---|
| Island decor ideas | Decorative pieces, discussion | Talk only | Vulps: rope behaviour, model source, decorative vs walkable |
| Cave detection | Detecting island zones, discussion | Talk only | Vulps: zone = placed box? overlaps? at Publish or live? |

## Wanted, no tab yet

See [[cleanup-backlog]].
