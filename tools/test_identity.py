#!/usr/bin/env python3
"""Usage: tools/test_identity.py [worktree]

Applies playtest's test identity to a worktree (docs/multitasking.md → playtest). Idempotent: re-run after every merge.
- Vulps.GrowAGarden becomes Vulps22.Test.GrowAGarden in every script, asmdef, scene, prefab and asset under
  Assets/#User, untracked Community Modules scripts included (namespace, using, asmdef name and references,
  the world's scripting assembly, m_EditorClassIdentifier).
- The world uploads as "Fractured Isles (Test)" to TEST_WORLD_ID, and SpacetimeDbClient points at TEST_STDB_HOST /
  TEST_STDB_DATABASE, both from tools/playtest.env. An unset value is skipped with a warning.
Refuses while Unity has the project open: the scene must not change on disk under a running editor.

With --resolve, it instead settles the conflicts of a merge in progress whose two sides differ only by the name
(an incoming `using` right above a renamed `namespace` line): such a block takes the incoming side, renamed.
"""
import os
import re
import subprocess
import sys
from pathlib import Path

LIVE = "Vulps.GrowAGarden"
TEST = "Vulps22.Test.GrowAGarden"
LIVE_DATABASE = "project-garden-0il6w"
SCENE = "Assets/#User/GrowAGarden/GrowAGardenScene.unity"
WORLD_NAME = "Fractured Isles"
SUFFIXES = {".cs", ".asmdef", ".unity", ".prefab", ".asset"}
NAME = re.compile(r"\b" + re.escape(LIVE) + r"\b")


def load_env(path):
    values = {}
    if path.exists():
        for line in path.read_text().splitlines():
            line = line.strip()
            if line and not line.startswith("#") and "=" in line:
                key, value = line.split("=", 1)
                values[key.strip()] = value.strip()
    return values


def read(path):
    with open(path, encoding="utf-8", errors="surrogateescape", newline="") as file:
        return file.read()


def write(path, text):
    with open(path, "w", encoding="utf-8", errors="surrogateescape", newline="") as file:
        file.write(text)


def editor_holds(root):
    lock = root / "Temp" / "UnityLockfile"
    if not lock.exists():
        return False
    result = subprocess.run(["fuser", str(lock)], capture_output=True, text=True)
    return bool(result.stdout.strip())


def rename_names(root):
    changed = []
    for path in (root / "Assets" / "#User").rglob("*"):
        if path.suffix not in SUFFIXES or not path.is_file() or "#Scripts Backup" in path.parts:
            continue
        text = read(path)
        lines = text.splitlines(keepends=True)
        renamed = "".join(line if line.lstrip().startswith("AssemblyName:") else NAME.sub(TEST, line) for line in lines)
        if renamed != text:
            write(path, renamed)
            changed.append(path)
    return changed


def set_field(text, field, value, start=0, end=None):
    pattern = re.compile(r"^(\s*" + re.escape(field) + r": ).*$", re.M)
    end = len(text) if end is None else end
    match = pattern.search(text, start, end)
    if not match:
        raise SystemExit(f"{field} not found in {SCENE}")
    return text[:match.start()] + match.group(1) + value + text[match.end():]


def world_config_span(text):
    start = text.find("  AssetName: " + WORLD_NAME)
    if start < 0:
        raise SystemExit(f"no WorldSDKConfig with AssetName {WORLD_NAME} in {SCENE}")
    end = text.find("\n--- !u!", start)
    return start, len(text) if end < 0 else end


def set_world(text, world_id):
    start, end = world_config_span(text)
    text = set_field(text, "AssetName", f"{WORLD_NAME} (Test)", start, end)
    if not world_id:
        print("warning: TEST_WORLD_ID unset; the world still uploads to its live target", file=sys.stderr)
        return text
    start, end = world_config_span(text)
    block = text[start:end]
    listed = block[block.find("  UploadedWorlds:"):]
    ids = re.findall(r"^  - Id: (\d+)$", listed, re.M)
    if world_id not in ids:
        raise SystemExit(f"world {world_id} is not in the scene's UploadedWorlds {ids}; open the SDK window once")
    text = set_field(text, "WorldIdForUpload", world_id, start, end)
    start, end = world_config_span(text)
    text = set_field(text, "DoReplaceExistingWorld", "1", start, end)
    start, end = world_config_span(text)
    return set_field(text, "SelectedIndexForWorldToReplace", str(ids.index(world_id)), start, end)


def set_database(text, host, database):
    if not host or not database:
        print("warning: TEST_STDB_HOST or TEST_STDB_DATABASE unset; playtest still uses the live database", file=sys.stderr)
        return text
    if database == LIVE_DATABASE:
        raise SystemExit("TEST_STDB_DATABASE is the live database; refusing")
    start = text.find("SpaceTimeDbClient\n")
    end = text.find("\n--- !u!", start)
    text = set_field(text, "_host", host, start, end)
    end = text.find("\n--- !u!", start)
    return set_field(text, "_database", database, start, end)


CONFLICT = re.compile(r"^<<<<<<< [^\n]*\n(.*?)^\|\|\|\|\|\|\| [^\n]*\n(.*?)^=======\n(.*?)^>>>>>>> [^\n]*\n",
                      re.M | re.S)


def settle(match):
    ours, base, theirs = match.group(1), NAME.sub(TEST, match.group(2)), match.group(3)
    if NAME.sub(TEST, ours) == base:
        return NAME.sub(TEST, theirs)
    if NAME.sub(TEST, theirs) == base:
        return ours
    return match.group(0)


def resolve(root):
    unmerged = subprocess.run(["git", "diff", "--name-only", "--diff-filter=U", "-z"], cwd=root, capture_output=True,
                              text=True, check=True).stdout.split("\0")
    for name in sorted(set(filter(None, unmerged))):
        path = root / name
        if path.suffix not in {".cs", ".asmdef"}:
            continue
        subprocess.run(["git", "checkout", "--conflict=diff3", "--", name], cwd=root, check=True)
        text = read(path)
        settled = CONFLICT.sub(settle, text)
        if settled != text:
            write(path, settled)
        if not CONFLICT.search(settled):
            subprocess.run(["git", "add", "--", name], cwd=root, check=True)
            print(f"resolved {name}")


def main():
    args = [arg for arg in sys.argv[1:] if arg != "--resolve"]
    root = Path(args[0] if args else ".").resolve()
    if "--resolve" in sys.argv:
        resolve(root)
        return
    if editor_holds(root):
        raise SystemExit(f"Unity has {root} open; close it first")
    env = load_env(Path(__file__).resolve().parent / "playtest.env")

    changed = rename_names(root)
    scene = root / SCENE
    text = read(scene)
    updated = set_database(set_world(text, env.get("TEST_WORLD_ID", "")), env.get("TEST_STDB_HOST", ""),
                           env.get("TEST_STDB_DATABASE", ""))
    if updated != text:
        write(scene, updated)
        if scene not in changed:
            changed.append(scene)
    for path in changed:
        print(os.path.relpath(path, root))


if __name__ == "__main__":
    main()
