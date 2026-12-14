#!/usr/bin/env bash
# Which Fabric.Packs.Tests classes a pull request's change can alter (#987), so that its shards run those and not all
# of them. Prints one line, "everything <reason>", "nothing <reason>" or "selected <reason>", and after "selected" the
# classes' full names, sorted, one per line. build/ci-plan.sh turns that into the run's shards.
#
# --changed names a file listing the changed paths, one per line, relative to the repository. Each is placed by the
# first rule that fits:
#   1. docs/ or a Markdown file at the root: selects nothing.
#   2. tests/Fabric.Packs.Tests/<Name>Tests.cs, directly in that directory: selects that class and every test class
#      whose source names it, since classes call each other's helpers; those are followed in turn, to the last. A
#      deleted file selects only the classes that name it. A file that holds no test ([Fact] or [Theory]) is a helper
#      under a test's name, and selects everything. Any such path, a deleted file's too, also selects the guards any
#      test class's file can alter: the test classes that read the test sources (PackUseOfTheGeneratorTests), those
#      whose source holds a pattern of C# files in double quotes, "*.cs", "*Tests.cs", in general an asterisk, then
#      letters, digits and dots, then .cs; and the test classes that read the test assembly's own tests
#      (TestShardTests, TestSplitTests), those whose source takes it through a test class, typeof(<Name>Tests).Assembly.
#   3. A file of an option's pack, one with a pack.yaml above it outside packs/base/ (as build/complete-profiles.sh
#      finds it): selects the classes the pack record says asked for that option's pack, or read every pack (*), and
#      every test class the record does not know. A pack asked for outside any test class (the record's * line)
#      selects everything.
#   4. Anything else selects everything: src/, build/, the catalog, a base pack, .github/, a path under packs/ in no
#      pack, and every other file under tests/.
# The pack record is build/test-packs.sh's, of a full run on main. It answers rule 3 only when its first line is
# "# inputs <sha256>" with the --inputs given, build/test-inputs.sh's fingerprint of the pull request's base: a
# missing record, or one of another state of the repository, selects everything rather than too little.
# Without --changed (a push to main) everything is selected. --repository is the tree the paths are of, this
# repository unless given.
# Usage: build/test-select.sh [--repository <dir>] [--changed <file>] [--inputs <sha256>] <pack record>
set -euo pipefail
export LC_ALL=C

usage="Usage: build/test-select.sh [--repository <dir>] [--changed <file>] [--inputs <sha256>] <pack record>"
repository="$(cd "$(dirname "$0")/.." && pwd)"
changed=""
inputs=""
while [ "$#" -gt 1 ]; do
  case "$1" in
    --repository) repository="$2" ;;
    --changed) changed="$2" ;;
    --inputs) inputs="$2" ;;
    *) break ;;
  esac
  shift 2
done
if [ "$#" -ne 1 ]; then
  echo "$usage" >&2
  exit 2
fi
record="$1"

if [ -z "$changed" ]; then
  echo "everything no list of changes"
  exit 0
fi
if [ ! -f "$changed" ]; then
  echo "build/test-select.sh: there is no list of changes at $changed." >&2
  exit 2
fi

tests="$repository/tests/Fabric.Packs.Tests"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# The files named like a test class, directly in the test project, that <pattern> matches: their names without .cs.
named_like_tests() {
  [ -d "$tests" ] || return 0
  (cd "$tests" && grep -l "$@" -- *Tests.cs 2> /dev/null || true) | sed 's/\.cs$//'
}

# The option whose pack holds a changed path under packs/, or nothing when no pack.yaml is above it (a pack the
# change removed, or a file outside any pack).
owning_option() {
  local directory
  directory="$(dirname "$1")"
  while [[ $directory == packs/* ]]; do
    if [ -f "$repository/$directory/pack.yaml" ]; then
      echo "${directory#packs/}" | tr / .
      return
    fi
    directory="$(dirname "$directory")"
  done
}

named_like_tests -E '\[(Fact|Theory)' | sort > "$work/classes"
: > "$work/options"
: > "$work/files"
: > "$work/selected"
test_class='^tests/Fabric\.Packs\.Tests/([A-Za-z0-9_]+Tests)\.cs$'
while IFS= read -r path || [ -n "$path" ]; do
  [ -n "$path" ] || continue
  case "$path" in
    docs/*) continue ;;
    */*) ;;
    *.md) continue ;;
  esac
  if [[ $path =~ $test_class ]]; then
    name="${BASH_REMATCH[1]}"
    if [ -f "$tests/$name.cs" ]; then
      if ! grep -qxF -- "$name" "$work/classes"; then
        echo "everything $path changed"
        exit 0
      fi
      echo "$name" >> "$work/selected"
    fi
    echo "$name" >> "$work/files"
    continue
  fi
  option=""
  [[ $path != packs/* ]] || option="$(owning_option "$path")"
  if [ -z "$option" ] || [[ $option == base.* ]]; then
    echo "everything $path changed"
    exit 0
  fi
  echo "$option" >> "$work/options"
done < "$changed"

if [ -s "$work/options" ]; then
  sort -u "$work/options" -o "$work/options"
  if [ ! -f "$record" ] || [ -z "$inputs" ] || [ "$(head -n 1 "$record")" != "# inputs $inputs" ]; then
    echo "everything the pack record is missing or of another state of the repository"
    exit 0
  fi
  outside="$(awk -F '\t' '
    FILENAME == ARGV[1] { changed[$0] = 1; next }
    $1 == "*" { count = split($2, used, " "); for (i = 1; i <= count; i++) { if (used[i] == "*" || used[i] in changed) { print used[i] } } }
  ' "$work/options" "$record" | sort -u | paste -s -d ' ' -)"
  if [ -n "$outside" ]; then
    echo "everything $outside changed and was asked for outside any test class"
    exit 0
  fi
  # A class the record does not know is new, or ran in no full run yet: nothing says which packs it asks for.
  awk -F '\t' '
    FILENAME == ARGV[1] { changed[$0] = 1; next }
    FILENAME == ARGV[2] {
      if ($0 ~ /^#/ || $1 == "*") { next }
      known[$1] = 1
      count = split($2, used, " ")
      for (i = 1; i <= count; i++) { if (used[i] == "*" || used[i] in changed) { asked[$1] = 1 } }
      next
    }
    { class = "Fabric.Packs.Tests." $0; if (!(class in known) || class in asked) { print } }
  ' "$work/options" "$record" "$work/classes" >> "$work/selected"
fi

# The files that name a changed test class, and those that name them, until no new one is found.
: > "$work/seen"
: > "$work/namers"
sort -u "$work/files" > "$work/queue"
while [ -s "$work/queue" ]; do
  : > "$work/next"
  while IFS= read -r name; do
    if grep -qxF -- "$name" "$work/seen"; then
      continue
    fi
    echo "$name" >> "$work/seen"
    named_like_tests -wF -e "$name" | grep -vxF -- "$name" >> "$work/next" || true
  done < "$work/queue"
  cat "$work/next" >> "$work/namers"
  sort -u "$work/next" > "$work/queue"
done

# A guard that scans the test sources, or lists the test assembly's tests, can be altered by any test class's file.
if [ -s "$work/files" ]; then
  named_like_tests -E -e '"\*[A-Za-z0-9.]*\.cs"|typeof\([A-Za-z0-9_]+Tests\)\.Assembly' >> "$work/namers"
fi

# What changed, for the reason: the options, then the test classes' files; the first ten, and how many more.
reason="$(
  { cat "$work/options"; sort -u "$work/files" | sed 's/$/.cs/'; } | awk '
    NR <= 10 { names = names (NR > 1 ? ", " : "") $0 }
    END {
      if (NR == 0) { print "only documentation changed" }
      else { print names (NR > 10 ? " and " (NR - 10) " more" : "") " changed" }
    }'
)"
sort -u "$work/selected" "$work/namers" | comm -12 - "$work/classes" > "$work/result"
if [ ! -s "$work/result" ]; then
  echo "nothing $reason"
  exit 0
fi
echo "selected $reason"
sed 's/^/Fabric.Packs.Tests./' "$work/result"
