#!/usr/bin/env bash
# Usage: tools/compile-check.sh [worktree]
# Opens the project headless with the project's editor, which imports and compiles, then reads the log: exit 0 when
# it compiled with no error. Unity can crash on shutdown after a good run, so the exit code is not trusted.
set -uo pipefail

project=$(realpath "${1:-.}")
version=$(sed -n 's/^m_EditorVersion: //p' "$project/ProjectSettings/ProjectVersion.txt")
unity="${UNITY_EDITOR:-$HOME/Unity/Hub/Editor/$version/Editor/Unity}"
mkdir -p "$project/Logs"
log="$project/Logs/compile-check.log"

rm -f "$project/Library/ilpp.pid"
started=$(date +%s)
bash -c '"$@"; true' _ "$unity" -batchmode -nographics -quit -projectPath "$project" -logFile "$log" > /dev/null 2>&1
seconds=$(( $(date +%s) - started ))

if grep -qE 'error CS[0-9]+|Scripts have compiler errors|Compilation failed' "$log"; then
  grep -E 'error CS[0-9]+' "$log" | sort -u >&2
  echo "compile FAILED in ${seconds}s; log: $log" >&2
  exit 1
fi
if ! grep -q 'Batchmode quit successfully' "$log"; then
  tail -20 "$log" >&2
  echo "Unity did not finish (${seconds}s); log: $log" >&2
  exit 1
fi
echo "compiled clean in ${seconds}s"
