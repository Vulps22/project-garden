#!/usr/bin/env bash
# Usage: tools/update-playtest.sh [--push]
# In the playtest worktree: merge origin/main, then every open PR labelled ready-for-playtest, then re-apply test
# identity and commit what it changed (docs/multitasking.md → playtest). Stops on a conflict it cannot settle,
# leaving the merge in progress to resolve by hand.
set -euo pipefail

tools=$(cd "$(dirname "$0")" && pwd)
push=0
[ "${1:-}" = "--push" ] && push=1

playtest=$(git worktree list --porcelain | awk '/^worktree /{w=substr($0, 10)} $0 == "branch refs/heads/playtest" {print w}')
if [ -z "$playtest" ]; then
  echo "no worktree on playtest; make one: tools/worktree.sh ../project-garden-playtest playtest main" >&2
  exit 1
fi
if [ "$(git config merge.ours.driver || true)" != true ]; then
  echo "clone setup missing (docs/multitasking.md → Clone setup)" >&2
  exit 1
fi

cd "$playtest"
if [ -n "$(git status --porcelain)" ]; then
  echo "$playtest has uncommitted changes; commit or drop them first" >&2
  exit 1
fi
python3 "$tools/test_identity.py" . > /dev/null

git fetch --quiet origin
merged=()
merge() {
  local ref=$1
  if ! git merge --no-ff --no-edit "$ref"; then
    python3 "$tools/test_identity.py" --resolve .
    if [ -n "$(git diff --name-only --diff-filter=U)" ]; then
      echo "conflict merging $ref in $playtest:" >&2
      git diff --name-only --diff-filter=U >&2
      echo "resolve, commit, then run this again" >&2
      exit 1
    fi
    git commit --no-edit
  fi
  merged+=("${ref#origin/}")
}

merge origin/main
while IFS= read -r branch; do
  [ -n "$branch" ] && merge "origin/$branch"
done < <(gh pr list --label ready-for-playtest --state open --json headRefName --jq '.[].headRefName')

python3 "$tools/test_identity.py" . > /dev/null
if [ -n "$(git status --porcelain --untracked-files=no)" ]; then
  git add -u
  git commit -m "chore(playtest): test identity after merging ${merged[*]}"
fi
git log --oneline -1

if [ "$push" = 1 ]; then
  git push origin playtest
fi
