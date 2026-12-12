---
tags:
  - process
---
# Multitasking

How several agent tabs work on the world at once without sharing one checkout, and how their work reaches a test
and then prod. Agreed with Vulps 2026-12-12; the repo config, build number, worktree and playtest tooling are built, each
section carries its own status.

## The rules

- **Features are built on feature branches,** each in its own worktree. Never in the shared main checkout.
- **Testing happens only on `playtest`.** Only a PR that passed there merges into `main`.
- **A tab lives as long as its issue.** It closes only when its issue closes, or when Vulps says its context is too
  long; then a fresh tab takes over, after the old one adds its work notes to the issue.
- **An issue closes only after it is tested on prod:** merged to `main`, uploaded from `main`, and passed in-world
  there. Passing on `playtest` is not enough.
- **`playtest` is long-lived and only merged into:** `main` and ready feature branches merge in, nothing merges
  out, and no feature branch pulls from it. A failed feature leaves it by a revert commit.
- **PRs merge into `main` with a merge commit,** never squash or rebase: `playtest` already holds those exact
  commits, so merging `main` in later adds nothing twice. `playtest` is then always `main` plus the features still
  being tested, plus test identity.
- **Branches are kept,** merged or not: GitHub does not delete a head branch on merge, and no one deletes a stale
  branch without Vulps.
- **Refine in the issue:** design talk, decisions (in Vulps's words) and open questions live in the issue body, kept
  up to date as it is refined; a tab's chat is not the record.
- **The issue carries the state between agents.** For now the coordinator does the work through helper tabs that
  end with their turn, so before any agent ends its turn it adds work notes to the issue for whatever its commits do
  not already show: decisions made, approaches tried and ruled out (and why), assumptions, and the next step. The
  next agent starts from the issue, not from a chat. Briefs use only the words "work notes" and "decisions"; other
  phrasings for this have been blocked by the provider.
- **Issue status** (GitHub's own issue status, not a Project): **Backlog** = needs refining, not ready to work;
  **Todo** = ready for an agent to pick up; **In progress** = something is actively working it; **In review** = a
  PR is open or merged to `playtest`. Set it with the `setIssueStatus` GraphQL mutation (`gh` has no flag yet).
- **What is live is read from git tags,** not from Vulps or log timestamps.
- **Clean tree, additive history** ([[conventions#Git|conventions → Git]]): every agent commits its work when done;
  a walk-back is a removal commit that says why.

## The loop

1. The coordinator opens a tab for a task. The tab makes a worktree on `feat/<name>`.
2. The agent builds, passes the headless compile check, pushes and opens a PR labelled `ready-for-playtest`, with
   its in-world test checklist in the PR body.
3. The coordinator merges `main` and every ready PR into `playtest`, and their checklists into one test sheet.
4. Vulps opens the playtest worktree in Unity, uploads, and walks the sheet: pass or fail per step.
5. Passing PRs merge to `main`; fails go back to their tab as PR comments. Prod uploads come only from `main`.
6. Vulps tests on prod; a pass closes the issue, and only then does its tab close.

## Clone setup

**Status (2026-12-12):** built. `.gitattributes` names two merge drivers that git only finds in a clone's own
config; run this once per clone (worktrees share it):

```sh
git config merge.ours.driver true
git config merge.unityyamlmerge.name "Unity SmartMerge"
git config merge.unityyamlmerge.driver "$HOME/Unity/Hub/Editor/6000.3.29f1/Editor/Data/Tools/UnityYAMLMerge merge -p %O %B %A %A"
git config merge.unityyamlmerge.recursive binary
```

- `BuildNumber.cs merge=ours`: a merge keeps the checked-out branch's build number ([[#Build number]]).
- `*.unity`, `*.prefab`, `*.asset` go through UnityYAMLMerge (Unity's SmartMerge), which merges scene and prefab
  YAML by object instead of by line. It must match the project's editor; change the path with the editor.
- Without this config git silently falls back to its normal text merge, so check `git config --get-regexp ^merge`
  in a new clone.
- Tracked for a worktree to open: `ProjectSettings/`, `Packages/manifest.json`, `Packages/packages-lock.json`.
  Never `Packages/com.somnilux.sdk` (embedded, third-party) or any Asset Store, Photon or Somnium folder: the repo
  is public.

## Worktrees

**Status (2026-12-12):** built and proven headless.

A plain `git worktree` is not a Unity project: `.gitignore` tracks only our folders, so the Somnium SDK, Photon,
the rest of Community Modules and `Library/` are missing. `tools/worktree.sh <path> <branch> [start-point]` makes
one: `git worktree add --no-checkout`, a `cp -a --reflink=always` of every top-level entry of the main checkout
(`Library/` included; not `.git`, `Temp`, `Logs`), then in the new worktree only: index and tracked files set to
the branch, other tabs' untracked files removed. `/home` is btrfs, so the copy takes about 5 s and ~100 MB of real
disk for 4.9 GB of files.

- **It drops `Library/ilpp.pid`** (and the `*-lock` files). A copied pid names the open editor's IL
  post-processing runner, and a headless Unity kills the runner it finds there: the first probe killed Vulps's.
- **Compile check:** `tools/compile-check.sh <worktree>` runs the project's editor with
  `-batchmode -nographics -quit` and reads `Logs/compile-check.log`. Unity 6000.3.29f1 segfaults on shutdown after
  a good run (exit 139), so the script trusts the log (`error CS`, `Batchmode quit successfully`), not the exit code.
- **Measured:** one fresh worktree 2:39 (60 s compiling); three at once 2:10 to 2:57 each, about 2.4 GB RAM each,
  next to Vulps's open editor; a re-run 1:20 to 1:35. The Personal licence served all three at once through the
  Hub's licensing client.

## playtest

**Status (2026-12-12):** built, merge and compile proven; test world and test database set.

- **Its own worktree,** `../project-garden-playtest`, holding only `playtest`, with its own warm `Library`.
- **`tools/update-playtest.sh [--push]`:** in that worktree, merge `origin/main`, then every open PR labelled
  `ready-for-playtest`, then re-run test identity and commit what it changed (a feature's new files arrive in the
  real namespace). It refuses a dirty tree, a clone without the merge drivers, or Unity holding the project open.
- **Test identity,** `tools/test_identity.py`, applied once and kept, re-applied after every merge:
  - `Vulps.GrowAGarden` → `Vulps22.Test.GrowAGarden` (assembly and namespace must be unique per Somnium world,
    [[community-modules]]) in every `.cs`, `.asmdef`, `.unity`, `.prefab`, `.asset` under `Assets/#User`: namespace
    and `using` lines, the asmdef name and its references, CM's renamed untracked scripts, the world's
    `ScriptingAssembly`, and the `m_EditorClassIdentifier` lines Unity writes (`Vulps.GrowAGarden::…`; scripts
    still link by GUID, but Unity rewrites them on save, so they are renamed up front);
  - the world's `WorldSDKConfig` in `GrowAGardenScene.unity`: `AssetName` "Fractured Isles (Test)", and
    `WorldIdForUpload` with `SelectedIndexForWorldToReplace` set to `TEST_WORLD_ID` from `tools/playtest.env` (it
    must already be in the scene's `UploadedWorlds` list, filled by the SDK window);
  - `SpaceTimeDbClient`'s `_host` and `_database` from `TEST_STDB_HOST` / `TEST_STDB_DATABASE`; the live
    `project-garden-0il6w` is refused.
- **Test world: 14030** ("Dummy World" in the SDK list), uploaded as "Fractured Isles (Test)". Live is 9107.
- **Test database: `project-garden-test`** on maincloud, one database kept for good (Vulps, 2026-12-12): never
  deleted or recreated, never `--delete-data` without asking Vulps. Publish to it from `stdb/` with
  `spacetime publish --no-config -s maincloud -p ./spacetimedb project-garden-test` when `playtest` carries a module
  change. Seeded 2026-12-12 with live's rows of `seed`, `plant`, `crop`, `item`, `buyable`, `sellable`,
  `lootable`, `installable`, `config` and its 15 published, undeleted islands (renumbered 1 to 15 in live's order,
  so the sequence stays free), by a one-use reducer published from a scratch copy of the module, then removed
  ([[persistence#Players and recovery|persistence]]); no player data. Players, keys and Thatch start fresh there.
- **A merge conflict** in a script or asmdef where one side only renamed (playtest's `namespace` line under an
  incoming `using`) is settled by `test_identity.py --resolve`: it takes the other side, renamed. Anything else
  stops the script with the merge in progress.
- Proven: test identity on `main` changes 291 tracked files line for line plus 57 untracked CM scripts and compiles
  as `Vulps22.Test.GrowAGarden.dll`; merging `feature/item-entity-refactor` into it, re-applying and compiling
  also passed.

## Build number

**Status (2026-12-12):** built, compiles headless; untested on a real upload.

- **`BuildNumber.cs`** (`Assets/#User/Community Modules/Scripts/GrowAGarden/`, `BuildNumber.Value`) holds the number and nothing else (one constant in a static class); `Logger` reads it for
  the session banner. It is committed on every branch.
- **On upload complete,** `BuildNumberBump` (`Assets/#User/GrowAGarden/Editor/BuildNumberBump.cs`):
  1. tags `HEAD` with the number just uploaded, `main/build-<n>` or `playtest/build-<n>` from the checked-out
     branch, moves `live/main` or `live/playtest` to it, and pushes the tags;
  2. raises the number by one and commits only `BuildNumber.cs` (`chore(build): <n>`).
  It tags whatever the tree state: opening the uploader and uploading always dirty `GrowAGardenScene.unity`, so a
  clean tree never happens. The tags are lightweight, as before.
- **Each branch counts its own uploads.** When `main` merges into `playtest`, both sides have changed
  `BuildNumber.cs`; `.gitattributes` has `BuildNumber.cs merge=ours`, so `playtest` keeps its own number. Git has
  no built-in `ours` driver: each clone runs `git config merge.ours.driver true` once (worktrees share it).
- **The banner names the branch:** both branches reach the same numbers, so it prints `typeof(Logger).Namespace`
  too, which test identity makes `Vulps22.Test…` on `playtest`.

## main

**Status (2026-12-12):** protected on GitHub. A change reaches `main` only by a PR (0 approvals needed); no force
push, no deletion; admins may bypass.

## Building it

**Status (2026-12-12):** what was proven, and what is left.

- **Fusion's config does not name our assembly.** `NetworkProjectConfig.fusion`'s `AssembliesToWeave` lists only
  Fusion, Photon and Somnium assemblies, and none of our scripts or CM's uses `[Networked]` or `[Rpc]`, so the
  rename needs no Fusion change.
- **The upload target is scene data,** set by script: `WorldSDKConfig` (in `GrowAGardenScene.unity`) holds
  `AssetName`, `WorldIdForUpload`, `SelectedIndexForWorldToReplace` and `ScriptingAssembly`; no second config.
- **Uploads are always manual, by Vulps** (2026-12-12): no headless or scripted upload, to the test world or live.
- **Several headless instances on the Personal licence:** three at once, beside the open editor (see Worktrees).
