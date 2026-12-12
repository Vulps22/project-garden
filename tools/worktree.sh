#!/usr/bin/env bash
# Usage: tools/worktree.sh <path> <branch> [start-point]
# A Unity-ready git worktree: the branch checked out, plus a reflinked copy of every untracked project part of the
# main checkout (Library/ included, so nothing reimports). docs/multitasking.md → Worktrees.
set -euo pipefail

if [ $# -lt 2 ]; then
  echo "usage: $0 <path> <branch> [start-point]" >&2
  exit 2
fi
target=$1
branch=$2
start=${3:-main}

source_root=$(git worktree list --porcelain | sed -n '1s/^worktree //p')
if [ -e "$target" ]; then
  echo "$target already exists" >&2
  exit 1
fi

if git -C "$source_root" show-ref --verify --quiet "refs/heads/$branch"; then
  git -C "$source_root" worktree add --no-checkout "$target" "$branch"
else
  git -C "$source_root" worktree add --no-checkout -b "$branch" "$target" "$start"
fi
target=$(realpath "$target")

shopt -s dotglob nullglob
for entry in "$source_root"/*; do
  case "$(basename "$entry")" in
    .git|Temp|Logs|.empryo|.claude) ;;
    *) cp -a --reflink=always "$entry" "$target/" ;;
  esac
done

rm -f "$target"/Library/ilpp.pid "$target"/Library/*-lock

cd "$target"
git reset -q
git checkout -q -- .
git ls-files --others --exclude-standard -z | xargs -0 -r rm -f --
git status --short
echo "worktree ready: $target on $branch"
