#!/usr/bin/env bash
# The fingerprint of a pull request's own diff (#987): the SHA-256 of its head against the commit the head shares with
# the base. A run whose owed jobs passed is kept for a later run of the same diff (build/ci-passed.sh,
# build/ci-plan.sh), and this is what "the same diff" means. It is the same before and after the base is merged into
# the head without touching what the head changed, and another for any change of the head: without rename detection, so
# where a file went counts, with full object names, and with a binary file's content.
# Exits 2 when either commit is not in the repository, or they share no ancestor.
# Usage: build/diff-fingerprint.sh <base> <head>
set -euo pipefail
export LC_ALL=C

if [ "$#" -ne 2 ]; then
  echo "Usage: build/diff-fingerprint.sh <base> <head>" >&2
  exit 2
fi
for commit in "$1" "$2"; do
  if ! git rev-parse --verify --quiet "$commit^{commit}" > /dev/null 2>&1; then
    echo "build/diff-fingerprint.sh: $commit is not a commit of this repository." >&2
    exit 2
  fi
done
if ! shared="$(git merge-base "$1" "$2")" || [ -z "$shared" ]; then
  echo "build/diff-fingerprint.sh: $1 and $2 share no ancestor." >&2
  exit 2
fi

git diff --no-color --no-ext-diff --no-renames --full-index --binary "$shared" "$2" | sha256sum | cut -d ' ' -f 1
