#!/usr/bin/env bash
# The state of the repository a pack record holds for (#987). The record (build/test-packs.sh) says which option packs
# each test class asked for, so that a pull request that changes a pack runs the classes that used it
# (build/test-select.sh). Which packs a class asks for can change with anything but the files the selection places
# without the record or by it: documentation (docs/ and the Markdown files at the root), which selects nothing, and
# the files of the option packs (packs/ outside packs/base/), whose changes are what the record answers. Their
# manifests are not among those: a pack.yaml says which modules its pack brings and pins, so it decides which other
# packs a class's selection asks for, and stays in the fingerprint. So this prints the SHA-256 of the tree's every
# other file, by name, mode and content: a record is used only for a pull request whose base has the fingerprint it
# was recorded with, and any other record selects everything.
# Exits 2 outside a git repository.
# Usage: build/test-inputs.sh [<tree-ish>]    (HEAD unless given, of the current directory's repository)
set -euo pipefail
export LC_ALL=C

tree="${1:-HEAD}"
if ! git rev-parse --git-dir > /dev/null 2>&1; then
  echo "build/test-inputs.sh: not in a git repository." >&2
  exit 2
fi

git ls-tree -r --full-tree "$tree" | awk -F '\t' '
  $2 ~ /^docs\// { next }
  $2 !~ /\// && $2 ~ /\.md$/ { next }
  $2 ~ /^packs\// && $2 !~ /^packs\/base\// && $2 !~ /\/pack\.yaml$/ { next }
  { print }
' | sha256sum | cut -d ' ' -f 1
