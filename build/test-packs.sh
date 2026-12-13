#!/usr/bin/env bash
# Prints the pack record of a full run (#987): which option packs each Fabric.Packs.Tests class asked for, so that a
# pull request that changes a pack runs the classes that used it (build/test-select.sh). Every shard writes the pairs
# it saw, <class><tab><option>, to a pack-use-<shard>.tsv among its reports (build/test-shard.sh); this joins them.
#   line 1: "# inputs <sha256>", the state of the repository the record is of (build/test-inputs.sh);
#   then one line per class the run timed, <Namespace.Class><tab><its options, sorted, separated by spaces>: just * for
#   a class that read every pack, and nothing after the tab for one that asked for none. A class the run did not time
#   gets no line, and the selection runs it with any changed pack;
#   last a line for the class *, if a pack was asked for outside any test class.
# The times are build/tests-all-ran.sh --times's, of the same run: its lines without # are the classes that ran.
# Usage: build/test-packs.sh <inputs sha256> <times file> <reports directory>
set -euo pipefail
export LC_ALL=C

if [ "$#" -ne 3 ]; then
  echo "Usage: build/test-packs.sh <inputs sha256> <times file> <reports directory>" >&2
  exit 2
fi
inputs="$1"
times="$2"
reports="$3"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

find "$reports" -type f -name 'pack-use-*.tsv' -exec cat {} + | sort -u > "$work/used"

echo "# inputs $inputs"
awk -F '\t' '
  function options(class) { return (class, "*") in pair ? "*" : substr(used[class], 2) }
  FILENAME == ARGV[1] {
    if (NF == 2 && $1 != "" && $2 != "") { pair[$1, $2] = 1; used[$1] = used[$1] " " $2 }
    next
  }
  $1 == "Fabric.Packs.Tests" && !index($2, "#") { print $2 "\t" options($2) }
  END { if ("*" in used) { print "*\t" options("*") } }
' "$work/used" "$times"
