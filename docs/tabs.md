---
tags:
  - process
---
# Tabs

The coordinator's board: every open agent tab in `project-garden` and `project-garden-creator`, what it does and
what it waits on. Kept by the coordinator tab; last updated 2026-12-12.

## project-garden (branch `main`)

| Tab | Issue | State |
|---|---|---|
| Issue 54 work (t_mxkt6ucl…_3) | #54 backpack mechanics | In review: PR #127; waits on playtest merge, test DB publish, upload |
| 82 Fence (t_mxl0r4xe…_4) | #82 full wood fence | In review: PR #128; conflicts with #127 in MarketApp.Keys.cs and the scene |

Besides the coordinator. Every tab follows [[multitasking]]: it lives as long as its issue. Open issues: [[todolist]].

## project-garden-creator (branch `main`)

| Tab | Issue | State |
|---|---|---|
| Creator #8 pipeline (child, ended) | creator #8 multitasking pipeline | In review: main e140667, playtest 706f659; waits on Vulps closing Unity on the creator playtest and setting TEST_WORLD_ID |
| Coordinator task (t_mxl16feg…_5) | creator #1 avatar copies: logs-only first | In review: creator PR #7; waits on Vulps upload + 2-player test + Player.log |

