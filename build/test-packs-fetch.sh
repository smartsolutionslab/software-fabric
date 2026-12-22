#!/usr/bin/env bash
# Fetches the pack record a pull request selects its test classes by (#987, build/test-select.sh) into
# <directory>/record.tsv: the artifact test-packs of the newest run of ci.yml on a push to main that has one
# unexpired. Only a run on main uploads it (ci.yml's build job, from build/test-packs.sh), and the runs and their
# artifacts are GitHub's record (gh api), so no job of a pull request can write what decides which of its tests run.
# Without such a run, or when GitHub does not answer, a ::warning:: goes to stderr, nothing is written and the script
# exits 0: without a record a changed pack selects every class.
# Needs gh with a token that may read the repository's runs (GH_TOKEN, actions: read), jq and GITHUB_REPOSITORY.
# Usage: build/test-packs-fetch.sh <directory>
set -euo pipefail
export LC_ALL=C

if [ "$#" -ne 1 ]; then
  echo "Usage: build/test-packs-fetch.sh <directory>" >&2
  exit 2
fi
directory="$1"
repository="${GITHUB_REPOSITORY:?build/test-packs-fetch.sh needs GITHUB_REPOSITORY}"

# No record is fetched, for the reason given; the run goes on.
nothing() {
  echo "::warning title=pack record::$1 Without main's pack record a changed pack selects every test class." >&2
  exit 0
}

listed="$(gh api "repos/$repository/actions/workflows/ci.yml/runs?event=push&branch=main&status=completed&per_page=20")" \
  || nothing "GitHub did not list the runs of ci.yml on main."
runs="$(jq -r '.workflow_runs[].id' <<<"$listed")" || nothing "GitHub's list of runs could not be read."
while read -r run; do
  [[ $run =~ ^[0-9]+$ ]] || continue
  artifacts="$(gh api "repos/$repository/actions/runs/$run/artifacts?per_page=100")" || nothing "GitHub did not list the artifacts of run $run."
  has="$(jq -r 'any(.artifacts[]; .name == "test-packs" and (.expired | not))' <<<"$artifacts")" || nothing "The artifacts of run $run could not be read."
  [ "$has" = true ] || continue
  # Into a directory of its own first, so a download that fails leaves nothing behind.
  work="$(mktemp -d)"
  trap 'rm -rf "$work"' EXIT
  gh run download "$run" --repo "$repository" --name test-packs --dir "$work" || nothing "The pack record of run $run could not be downloaded."
  [ -f "$work/record.tsv" ] || nothing "The test-packs artifact of run $run holds no record.tsv."
  mkdir -p "$directory"
  mv "$work/record.tsv" "$directory/record.tsv"
  echo "The pack record is that of run $run on main." >&2
  exit 0
done <<<"$runs"

nothing "None of the last runs of ci.yml on main has a pack record."
