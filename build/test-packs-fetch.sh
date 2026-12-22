#!/usr/bin/env bash
# Fetches the pack record a pull request selects its test classes by (#987, build/test-select.sh) into
# <directory>/record.tsv, and beside it since.txt, the paths changed on main from the commit the record is of to
# <base>, one per line, by which the selection decides whether the record holds for the base (#1033). <base> is the
# commit the pull request started from, in the current directory's repository.
#
# The record is the artifact test-packs of the newest run of ci.yml on a push to main that is of a commit in <base>'s
# history and has one unexpired, among the last 20 completed. Only a run on main uploads it (ci.yml's build job, from
# build/test-packs.sh), and the runs, their commits and their artifacts are GitHub's record (gh api), so no job of a
# pull request can write what decides which of its tests run. The commit is only ever the one GitHub names for the run: the record's first line,
# "# inputs <sha256>", must be that commit's (build/test-inputs.sh), so it can reject the record but never say what it
# is of. No older run is tried for a record that is rejected.
# Without such a record, or when GitHub does not answer, a ::warning:: goes to stderr, nothing is written and the script
# exits 0: without a record a changed pack selects every class. Exits 2 when <base> is not a commit.
# Needs gh with a token that may read the repository's runs (GH_TOKEN, actions: read), jq, GITHUB_REPOSITORY, and a
# clone that holds main's history (fetch-depth: 0).
# Usage: build/test-packs-fetch.sh <directory> <base>
set -euo pipefail
export LC_ALL=C

if [ "$#" -ne 2 ]; then
  echo "Usage: build/test-packs-fetch.sh <directory> <base>" >&2
  exit 2
fi
directory="$1"
if ! base="$(git rev-parse --verify --quiet "$2^{commit}")"; then
  echo "build/test-packs-fetch.sh: '$2' is not a commit." >&2
  exit 2
fi
here="$(cd "$(dirname "$0")" && pwd)"
repository="${GITHUB_REPOSITORY:?build/test-packs-fetch.sh needs GITHUB_REPOSITORY}"

# No record is fetched, for the reason given; the run goes on.
nothing() {
  echo "::warning title=pack record::$1 Without main's pack record a changed pack selects every test class." >&2
  exit 0
}

listed="$(gh api "repos/$repository/actions/workflows/ci.yml/runs?event=push&branch=main&status=completed&per_page=20")" \
  || nothing "GitHub did not list the runs of ci.yml on main."
# Newest first as GitHub lists them: id and head commit.
runs="$(jq -r '.workflow_runs[] | "\(.id) \(.head_sha)"' <<<"$listed")" || nothing "GitHub's list of runs could not be read."
while read -r run commit; do
  [[ $run =~ ^[0-9]+$ && $commit =~ ^[0-9a-f]{40}$ ]] || continue
  git cat-file -e "$commit^{commit}" 2> /dev/null || continue
  git merge-base --is-ancestor "$commit" "$base" 2> /dev/null || continue
  artifacts="$(gh api "repos/$repository/actions/runs/$run/artifacts?per_page=100")" || nothing "GitHub did not list the artifacts of run $run."
  has="$(jq -r 'any(.artifacts[]; .name == "test-packs" and (.expired | not))' <<<"$artifacts")" || nothing "The artifacts of run $run could not be read."
  [ "$has" = true ] || continue
  # Into a directory of its own first, so a download that fails leaves nothing behind.
  work="$(mktemp -d)"
  trap 'rm -rf "$work"' EXIT
  gh run download "$run" --repo "$repository" --name test-packs --dir "$work" || nothing "The pack record of run $run could not be downloaded."
  [ -f "$work/record.tsv" ] || nothing "The test-packs artifact of run $run, of commit $commit, holds no record.tsv."
  inputs="$("$here/test-inputs.sh" "$commit")" || nothing "The state of commit $commit, of run $run, could not be read."
  [ "$(head -n 1 "$work/record.tsv")" = "# inputs $inputs" ] || nothing "The pack record of run $run is not of its commit $commit."
  # Without rename detection a moved file lists the path it left and the one it reached.
  git diff --name-only --no-renames "$commit" "$base" > "$work/since.txt" || nothing "The paths changed since commit $commit, of run $run, could not be listed."
  distance="$(git rev-list --count "$commit..$base")" || nothing "The commits since commit $commit, of run $run, could not be counted."
  paths="$(awk 'END { print NR }' "$work/since.txt")"
  mkdir -p "$directory"
  mv "$work/record.tsv" "$work/since.txt" "$directory/"
  echo "The pack record is that of run $run on main, of commit $commit, $distance commit(s) before the base $base; $paths path(s) changed between them." >&2
  exit 0
done <<<"$runs"

nothing "None of the last runs of ci.yml on main of a commit in the base's history has a pack record."
