#!/usr/bin/env bash
# Runs one of two parts of the .NET tests, so CI can run both at the same time.
# Usage: eng/run-tests.sh <1|2> [Debug|Release] [--list]   (expects a prior `dotnet build` in that configuration)
#   --list prints what the part would run.
#
# Each part takes every other integration test class; part 1, which gets the faster ones, also takes the other test
# projects. The classes come from the built tests, so a new one is always in exactly one part.
set -euo pipefail

part="${1:-}"
configuration="${2:-Debug}"
if [[ "$part" != [12] || "$configuration" != @(Debug|Release) ]]; then
  echo "Usage: $0 <1|2> [Debug|Release] [--list]" >&2
  exit 64
fi
cd "$(dirname "$0")/.."

integration=Noetrum.IntegrationTests
runner() { echo "tests/$1/bin/$configuration/net10.0/$1"; }

all=$("$(runner $integration)" -list classes -noLogo)
mapfile -t classes < <(grep "^$integration\." <<<"$all" | LC_ALL=C sort | awk -v part="$part" 'NR % 2 == part % 2')
if [[ ${#classes[@]} -eq 0 ]]; then
  echo "No integration test classes found." >&2
  exit 1
fi

projects=()
if [[ "$part" == 1 ]]; then
  mapfile -t projects < <(git grep -l 'Include="xunit.v3"' -- 'tests/*.csproj' | xargs -n1 basename -s .csproj | grep -vx "$integration")
fi

if [[ "${3:-}" == --list ]]; then
  printf '%s\n' "${classes[@]}" "${projects[@]}"
  exit
fi

# Everything runs, also after a failure, so one run shows all that's wrong.
failed=()
for project in "${projects[@]}"; do
  echo "== $project"
  "$(runner "$project")" -noLogo || failed+=("$project")
done

echo "== $integration, part $part (${#classes[@]} classes)"
filters=()
for class in "${classes[@]}"; do
  filters+=(-class "$class")
done
"$(runner $integration)" -noLogo "${filters[@]}" || failed+=("$integration")

if [[ ${#failed[@]} -gt 0 ]]; then
  echo "Failed: ${failed[*]}" >&2
  exit 1
fi
