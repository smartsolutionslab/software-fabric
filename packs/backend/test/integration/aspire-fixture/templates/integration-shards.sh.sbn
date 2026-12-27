#!/usr/bin/env bash
# Plans the shards CI runs tests/Integration.Tests in, for .github/scripts/test.sh: the class names come on stdin, one
# per line, and every one of them goes to exactly one shard.
#
# Usage: bash .github/scripts/integration-shards.sh list        the shards the classes take, as JSON: [1,2]; [] for one job
#        bash .github/scripts/integration-shards.sh plan <n>    "<shard> <class>" per class, over n shards
#
# tests/Integration.Tests/shard-weights.txt says how many seconds a class takes; one it does not name counts as 5. There
# are as many shards as keep each near seconds_per_shard, never more than classes and at most the setting
# backend.test.integration.aspire-fixture.shards of fabric.yaml, read here on every run; at 1, its default, one
# job is always enough. The heaviest class goes first, each to the shard with the least so far, so the plan is the same in
# every job.
set -euo pipefail
export LC_ALL=C

cd "$(dirname "$0")/../.."

# Every shard starts the application, so a shorter one costs more than it saves.
seconds_per_shard=500
weights=tests/Integration.Tests/shard-weights.txt
setting=backend.test.integration.aspire-fixture.shards

fail() {
  echo "integration-shards.sh: $1" >&2
  exit 1
}

case "${1:-}" in
  list) [ "$#" -eq 1 ] || fail "list takes nothing more." ;;
  plan) [[ "$#" -eq 2 && "$2" =~ ^[1-9][0-9]*$ ]] || fail "plan takes a number of shards, at least 1." ;;
  *) fail "list or plan <n>, not '${1:-}'." ;;
esac

wrong="$(awk '!/^[[:space:]]*(#|$)/ && !/^[1-9][0-9]* [A-Za-z_][A-Za-z0-9_]*[[:space:]]*$/ { print FILENAME ":" FNR ": \047" $0 "\047 is not a whole number of seconds and a class name."; exit }' "$weights")"
[ -z "$wrong" ] || fail "$wrong"

weighed="$(sort -u | awk '
  FILENAME == ARGV[1] { if ($1 ~ /^[0-9]+$/) { seconds[$2] = $1 }; next }
  NF { print ($1 in seconds) ? seconds[$1] : 5, $1 }
' "$weights" -)"

if [ "$1" = list ]; then
  most="$(sed -n "s/^  ${setting//./\\.}: *//p" fabric.yaml | sed 's/[[:space:]]*\(#.*\)\{0,1\}$//')"
  [[ "$most" =~ ^[1-9][0-9]*$ ]] || fail "$setting is '$most' in fabric.yaml, not a whole number of at least 1."
  awk -v most="$most" -v each="$seconds_per_shard" '
    NF { total += $1; classes++ }
    END {
      count = int((total + each - 1) / each)
      if (count > most) { count = most }
      if (count > classes) { count = classes + 0 }
      if (count == 1) { count = 0 }
      for (shard = 1; shard <= count; shard++) { list = list (shard > 1 ? "," : "") shard }
      print "[" list "]"
    }
  ' <<< "$weighed"
else
  sort -k1,1nr -k2,2 <<< "$weighed" | awk -v count="$2" '
    NF {
      best = 1
      for (shard = 2; shard <= count; shard++) { if (load[shard] < load[best]) { best = shard } }
      load[best] += $1
      print best, $2
    }
  '
fi
