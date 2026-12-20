#!/usr/bin/env bash
# What a run of ci.yml owes (#987), worked out once in its plan job so every later job reads the same answer. Prints
# lines for $GITHUB_OUTPUT on stdout and messages on stderr, like build/complete-profiles.sh:
#   selection  everything, selected or nothing: the Fabric.Packs.Tests classes the change can alter
#              (build/test-select.sh, from --changed, --inputs and the pack record). A selection without test times
#              cannot be split, and becomes everything.
#   reason     why, in one line.
#   selected   the selected classes, one per line; empty unless selection is selected.
#   shards     the split, one line per shard (build/test-split.sh): of every class for everything, of the selected
#              classes alone (--only) for selected, empty for nothing.
#   matrix     the shard numbers as JSON: [1,...,lines+1] for everything, where the shard after the split's last line
#              runs the rest; [1,...,lines] for selected, which has no rest; [] for nothing.
#   digest     with --fingerprint, and not on a draft: the SHA-256 of what the run owes, which is the fingerprint of
#              the pull request's diff, the selection, the selected classes and the --affected profiles. Empty
#              otherwise: a push to main, and a draft, keep and leave no result.
#   heavy      what becomes of the test shards and the profile jobs: draft with --draft, where only the fast stage
#              runs; kept when a line of the --passed file is this digest and a run, so the same diff owing the same
#              already passed in that run; else run.
#   kept-run   that run, the first such line's, when kept.
# --passed names build/ci-passed.sh's answer: a line "<digest> <run url>" per earlier run of this diff that passed,
# newest first. --fingerprint is build/diff-fingerprint.sh's, of the pull request's own diff. --affected is the
# profiles job's list of affected profiles, as text; --repository, --changed and --inputs are build/test-select.sh's.
# Usage: build/ci-plan.sh [--repository <dir>] [--changed <file>] [--inputs <sha256>] [--fingerprint <sha256>]
#                         [--affected <json>] [--draft] [--passed <file>] <history> <pack record> <build/test-shards.txt>
set -euo pipefail
export LC_ALL=C

here="$(cd "$(dirname "$0")" && pwd)"
selecting=()
fingerprint=""
affected=""
draft=""
passed=""
while [ "$#" -gt 3 ]; do
  case "$1" in
    --repository | --changed | --inputs) selecting+=("$1" "$2"); shift 2 ;;
    --fingerprint) fingerprint="$2"; shift 2 ;;
    --affected) affected="$2"; shift 2 ;;
    --passed) passed="$2"; shift 2 ;;
    --draft) draft=1; shift ;;
    *) break ;;
  esac
done
if [ "$#" -ne 3 ]; then
  echo "Usage: build/ci-plan.sh [--repository <dir>] [--changed <file>] [--inputs <sha256>] [--fingerprint <sha256>] [--affected <json>] [--draft] [--passed <file>] <history> <pack record> <build/test-shards.txt>" >&2
  exit 2
fi
history="$1"
record="$2"
fallback="$3"

answer="$("$here/test-select.sh" ${selecting[@]+"${selecting[@]}"} "$record")"
first="$(head -n 1 <<<"$answer")"
selection="${first%% *}"
reason="${first#* }"
selected="$(tail -n +2 <<<"$answer")"
case "$selection" in
  everything | selected | nothing) ;;
  *)
    echo "build/test-select.sh answered neither everything, selected nor nothing: $first" >&2
    exit 1
    ;;
esac
if [ "$selection" = selected ] && [ ! -s "$history" ]; then
  selection=everything
  reason="$reason; no test times are cached to split the selected classes by"
  selected=""
fi

shards=""
count=0
case "$selection" in
  everything)
    shards="$("$here/test-split.sh" "$history" "$fallback")"
    count=$(($(grep -cvE '^[[:space:]]*(#|$)' <<<"$shards" || true) + 1))
    ;;
  selected)
    work="$(mktemp -d)"
    trap 'rm -rf "$work"' EXIT
    printf '%s\n' "$selected" > "$work/selected"
    shards="$("$here/test-split.sh" --only "$work/selected" "$history" "$fallback")"
    count="$(grep -cvE '^[[:space:]]*(#|$)' <<<"$shards" || true)"
    ;;
esac
matrix=""
for ((shard = 1; shard <= count; shard++)); do
  matrix="$matrix${matrix:+,}$shard"
done

digest=""
if [ -n "$fingerprint" ] && [ -z "$draft" ]; then
  digest="$(printf '%s\n%s\n%s\n%s\n' "$fingerprint" "$selection" "$selected" "$affected" | sha256sum | cut -d ' ' -f 1)"
fi
heavy=run
kept=""
if [ -n "$draft" ]; then
  heavy=draft
elif [ -n "$digest" ] && [ -n "$passed" ] && [ -f "$passed" ]; then
  # A digest is matched whole, and only on a line that also names its run.
  kept="$(awk -v digest="$digest" 'NF == 2 && $1 == digest { print $2; exit }' "$passed")"
  [ -z "$kept" ] || heavy=kept
fi

echo "The test classes this run owes: $selection ($reason), in $count shard(s); the test shards and profile jobs: $heavy${kept:+ ($kept)}." >&2
echo "selection=$selection"
echo "reason=$reason"
echo "selected<<END_OF_SELECTED"
[ -z "$selected" ] || echo "$selected"
echo "END_OF_SELECTED"
echo "shards<<END_OF_SHARDS"
[ -z "$shards" ] || echo "$shards"
echo "END_OF_SHARDS"
echo "matrix=[$matrix]"
echo "digest=$digest"
echo "heavy=$heavy"
echo "kept-run=$kept"
