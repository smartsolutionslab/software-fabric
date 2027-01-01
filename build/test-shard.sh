#!/usr/bin/env bash
# Runs one shard of the tests (ci.yml's tests job), or the fast stage's tests (its fast job).
# Shard n runs the Fabric.Packs.Tests classes on the nth line of the split, build/ci-plan.sh's in CI and
# build/test-shards.txt unless one is given; the shard after the last line runs every class of Fabric.Packs.Tests the
# split does not name, so a new class runs without anyone assigning it. A name <Namespace.Class>#<Method> is one method
# of a class the split runs in parts (#738); xUnit ANDs a class filter with a method filter, so a shard that runs such
# a part names its whole classes by method too (<Namespace.Class>.*). build/tests-all-ran.sh then checks, from the
# xUnit XML reports each shard writes, that every test method ran in exactly one shard.
# A numbered shard also writes <results directory>/pack-use-<shard>.tsv, the option packs each of its test classes
# asked for (FABRIC_PACK_USE, #987); build/test-packs.sh makes a full run's pack record from them.
# "fast" runs every other test project, Fabric.Core.Tests and Fabric.Cli.Tests today, whole (#987): they take two
# to four minutes (#1147) and need the SDK and git alone, so they run before any shard, and a new test project runs
# there without anyone assigning it. Arguments after the results directory go to every run, such as a filter; ci.yml
# passes none.
# Needs a Release build of the solution, and for a numbered shard what the tests need: Docker, Node 22 with pnpm, the
# Aspire CLI bundle and Playwright's Chromium.
# Usage: build/test-shard.sh <shard> <results directory> [<split>]
#        build/test-shard.sh fast <results directory> [<argument of dotnet test>...]
set -euo pipefail

shard="$1"
results="${2:-}"
repository="$(cd "$(dirname "$0")/.." && pwd)"

usage="Usage: build/test-shard.sh <shard> <results directory> [<split>] | fast <results directory> [<argument>...]"
if [ "$shard" = fast ]; then
  if [ -z "$results" ]; then
    echo "$usage" >&2
    exit 1
  fi
  cd "$repository"
  status=0
  for project in tests/*/*.Tests.csproj; do
    [ "$(basename "$project" .csproj)" != Fabric.Packs.Tests ] || continue
    dotnet test --project "$project" -c Release --no-build --results-directory "$results" --report-xunit-xml -p:TestShard=fast "${@:3}" || status=1
  done
  exit "$status"
fi

split="${3:-$repository/build/test-shards.txt}"
shards=()
while read -r line; do
  shards+=("$line")
done < <(grep -vE '^[[:space:]]*(#|$)' "$split")
rest=$((${#shards[@]} + 1))

if ! [[ "$shard" =~ ^[1-9][0-9]*$ ]] || [ "$shard" -gt "$rest" ]; then
  echo "There is no shard $shard: the split names ${#shards[@]}, and shard $rest runs the rest." >&2
  exit 1
fi
if [ -z "$results" ]; then
  echo "$usage" >&2
  exit 1
fi

cd "$repository"
mkdir -p "$results"
FABRIC_PACK_USE="$(cd "$results" && pwd)/pack-use-$shard.tsv"
export FABRIC_PACK_USE
# The assembly names its report after itself and the shard (tests/Directory.Build.targets).
arguments=(-c Release --no-build --results-directory "$results" --report-xunit-xml "-p:TestShard=$shard")
if [ "$shard" -lt "$rest" ]; then
  line="${shards[$((shard - 1))]}"
  for name in $line; do
    if [[ "$line" == *"#"* ]]; then
      [[ "$name" == *"#"* ]] && arguments+=(--filter-method "${name/\#/.}") || arguments+=(--filter-method "$name.*")
    else
      arguments+=(--filter-class "$name")
    fi
  done
else
  # Excluding filters of both kinds leave out what either names.
  for line in "${shards[@]}"; do
    for name in $line; do
      [[ "$name" == *"#"* ]] && arguments+=(--filter-not-method "${name/\#/.}") || arguments+=(--filter-not-class "$name")
    done
  done
fi
dotnet test --project tests/Fabric.Packs.Tests/Fabric.Packs.Tests.csproj "${arguments[@]}"
