#!/usr/bin/env bash
# The earlier results a run of a pull request may keep (#987): one line "<digest> <run url>" per run, newest first.
# build/ci-plan.sh keeps the first whose digest is this run's, and the test shards and profile jobs are not run again.
#
# What is kept decides what is skipped, so nothing a pull request's own jobs can write is believed. The runs, their
# commits and their conclusions are GitHub's record (gh api); a run counts when all of these hold:
#   - it is a successful run of ci.yml for a pull request on the head branch, GitHub names this pull request for it,
#     and its head is of this repository, not a fork;
#   - its head commit is in the local repository, and that commit's diff has the fingerprint of this head's
#     (build/diff-fingerprint.sh, recomputed here from git): a commit that carries code to plant a result has another
#     diff than the one it plants for;
#   - it left an unexpired artifact named ci-passed-<digest>, which ci.yml's record job uploads once the build job and
#     every profile job succeeded. The digest, 64 hexadecimal digits, says what that run owed (build/ci-plan.sh).
# When GitHub does not answer, a ::warning:: goes to stderr, no line is printed and the script exits 0: nothing is
# kept, and the run goes on.
# Needs gh with a token that may read the repository's runs (GH_TOKEN, actions: read), jq, GITHUB_REPOSITORY, and a
# clone that holds the earlier heads (fetch-depth: 0).
# Usage: build/ci-passed.sh <pull request number> <head ref> <base> <head>
set -euo pipefail
export LC_ALL=C

if [ "$#" -ne 4 ]; then
  echo "Usage: build/ci-passed.sh <pull request number> <head ref> <base> <head>" >&2
  exit 2
fi
number="$1"
ref="$2"
base="$3"
head="$4"
here="$(cd "$(dirname "$0")" && pwd)"
repository="${GITHUB_REPOSITORY:?build/ci-passed.sh needs GITHUB_REPOSITORY}"
server="${GITHUB_SERVER_URL:-https://github.com}"

# Nothing is kept, for the reason given; the run goes on.
nothing() {
  echo "::warning title=kept results::$1 No earlier result is kept." >&2
  exit 0
}

[[ $number =~ ^[0-9]+$ ]] || nothing "'$number' is not a pull request's number."
fingerprint="$("$here/diff-fingerprint.sh" "$base" "$head")" || nothing "This head's diff has no fingerprint."
branch="$(jq -rn --arg ref "$ref" '$ref | @uri')"
listed="$(gh api "repos/$repository/actions/workflows/ci.yml/runs?event=pull_request&status=success&branch=$branch&per_page=20")" \
  || nothing "GitHub did not list the runs of ci.yml."
# The runs of this pull request and repository that succeeded, newest first as GitHub lists them: id and head commit.
runs="$(jq -r --arg repository "$repository" --argjson number "$number" '
  .workflow_runs[]
  | select(.conclusion == "success" and .head_repository.full_name == $repository)
  | select(any(.pull_requests[]?; .number == $number))
  | "\(.id) \(.head_sha)"' <<<"$listed")" || nothing "GitHub's list of runs could not be read."

kept=""
while read -r run commit; do
  [[ $run =~ ^[0-9]+$ && $commit =~ ^[0-9a-f]{40}$ ]] || continue
  git cat-file -e "$commit^{commit}" 2> /dev/null || continue
  [ "$("$here/diff-fingerprint.sh" "$base" "$commit" 2> /dev/null || true)" = "$fingerprint" ] || continue
  artifacts="$(gh api "repos/$repository/actions/runs/$run/artifacts?per_page=100")" || nothing "GitHub did not list the artifacts of run $run."
  names="$(jq -r '.artifacts[] | select(.expired | not) | .name | select(startswith("ci-passed-")) | ltrimstr("ci-passed-")' <<<"$artifacts")" \
    || nothing "The artifacts of run $run could not be read."
  while IFS= read -r digest; do
    [[ $digest =~ ^[0-9a-f]{64}$ ]] || continue
    kept="$kept$digest $server/$repository/actions/runs/$run"$'\n'
  done <<<"$names"
done <<<"$runs"

printf '%s' "$kept"
