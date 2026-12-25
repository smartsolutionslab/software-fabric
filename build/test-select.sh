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
# The pack record is build/test-packs.sh's, of a full run on main of an earlier commit than the pull request's base, or
# of the base itself. --since names a file listing the paths changed on main from that commit to the base, one per line
# (build/test-packs-fetch.sh's since.txt), and rule 3, the only one that reads the record, asks them whether it still
# holds for the base (#1033):
#   - Without the record or that file, everything is selected.
#   - Documentation, as in rule 1, and a file of an option's pack leave the record as it is. A pack's manifest does
#     not: a pack.yaml decides which other packs a class's selection asks for.
#   - A test class's file, as in rule 2, leaves it unanswered for the classes rule 2 selects for that file: they count
#     as unknown to the record, and stderr names them.
#   - Any other path means the record does not hold, and everything is selected rather than too little.
# Without --changed (a push to main) everything is selected. --repository is the tree the paths are of, this
# repository unless given.
# Usage: build/test-select.sh [--repository <dir>] [--changed <file>] [--since <file>] <pack record>
set -euo pipefail
export LC_ALL=C

usage="Usage: build/test-select.sh [--repository <dir>] [--changed <file>] [--since <file>] <pack record>"
repository="$(cd "$(dirname "$0")/.." && pwd)"
changed=""
since=""
while [ "$#" -gt 1 ]; do
  case "$1" in
    --repository) repository="$2" ;;
    --changed) changed="$2" ;;
    --since) since="$2" ;;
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
# None is an answer; a search that failed is not, and ends the script with 2 rather than leave a class out.
named_like_tests() {
  local status=0
  compgen -G "$tests/*Tests.cs" > /dev/null || return 0
  (cd "$tests" || exit 2; grep -l "$@" -- *Tests.cs) > "$work/matched" || status=$?
  if [ "$status" -gt 1 ]; then
    echo "build/test-select.sh: the test classes in $tests could not be searched." >&2
    return 2
  fi
  sed 's/\.cs$//' "$work/matched"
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

# Places the paths a file lists by rules 1 to 3, up to the first that none of them fits, which goes into $unplaced:
# <to>.options gets the options whose packs changed, <to>.files the test classes' files, deleted ones too, by class
# name, and <to>.classes those that exist. With --manifests-unplaced no rule fits a pack.yaml.
unplaced=""
place() {
  local list="$1" to="$2" manifests="${3:-}" path name option
  : > "$to.options"
  : > "$to.files"
  : > "$to.classes"
  unplaced=""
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
          unplaced="$path"
          return
        fi
        echo "$name" >> "$to.classes"
      fi
      echo "$name" >> "$to.files"
      continue
    fi
    option=""
    # A base pack's file is one by its path, whatever manifests the pull request's tree holds.
    [[ $path != packs/* || $path == packs/base/* ]] || option="$(owning_option "$path")"
    if [ -z "$option" ] || [[ $manifests == --manifests-unplaced && $path == */pack.yaml ]]; then
      unplaced="$path"
      return
    fi
    echo "$option" >> "$to.options"
  done < "$list"
}

# The test classes rule 2 selects for the files place put into <to>.files, sorted, into <to>.reached.
reach() {
  local to="$1" name
  # The files that name a changed test class, and those that name them, until no new one is found.
  : > "$work/seen"
  : > "$work/namers"
  sort -u "$to.files" > "$work/queue"
  while [ -s "$work/queue" ]; do
    : > "$work/next"
    while IFS= read -r name; do
      if grep -qxF -- "$name" "$work/seen"; then
        continue
      fi
      echo "$name" >> "$work/seen"
      named_like_tests -wF -e "$name" > "$work/found"
      grep -vxF -- "$name" "$work/found" >> "$work/next" || true
    done < "$work/queue"
    cat "$work/next" >> "$work/namers"
    sort -u "$work/next" > "$work/queue"
  done
  # A guard that scans the test sources, or lists the test assembly's tests, can be altered by any test class's file.
  if [ -s "$to.files" ]; then
    named_like_tests -E -e '"\*[A-Za-z0-9.]*\.cs"|typeof\([A-Za-z0-9_]+Tests\)\.Assembly' >> "$work/namers"
  fi
  sort -u "$to.classes" "$work/namers" | comm -12 - "$work/classes" > "$to.reached"
}

# The lines read, on one line: the first ten, and how many more.
first_ten() {
  awk '
    NR <= 10 { names = names (NR > 1 ? ", " : "") $0 }
    END { print names (NR > 10 ? " and " (NR - 10) " more" : "") }'
}

named_like_tests -E '\[(Fact|Theory)' | sort > "$work/classes"
: > "$work/selected"
test_class='^tests/Fabric\.Packs\.Tests/([A-Za-z0-9_]+Tests)\.cs$'
place "$changed" "$work/changed"
if [ -n "$unplaced" ]; then
  echo "everything $unplaced changed"
  exit 0
fi
reach "$work/changed"

if [ -s "$work/changed.options" ]; then
  sort -u "$work/changed.options" -o "$work/changed.options"
  if [ ! -f "$record" ] || [ -z "$since" ] || [ ! -f "$since" ]; then
    echo "everything the pack record is missing"
    exit 0
  fi
  place "$since" "$work/since" --manifests-unplaced
  if [ -n "$unplaced" ]; then
    echo "everything the pack record does not hold for the base: $unplaced changed on main since its commit"
    exit 0
  fi
  outside="$(awk -F '\t' '
    FILENAME == ARGV[1] { changed[$0] = 1; next }
    $1 == "*" { count = split($2, used, " "); for (i = 1; i <= count; i++) { if (used[i] == "*" || used[i] in changed) { print used[i] } } }
  ' "$work/changed.options" "$record" | sort -u | paste -s -d ' ' -)"
  if [ -n "$outside" ]; then
    echo "everything $outside changed and was asked for outside any test class"
    exit 0
  fi
  reach "$work/since"
  if [ -s "$work/since.reached" ]; then
    echo "The pack record counts $(awk 'END { print NR }' "$work/since.reached") class(es) as unknown, changed on main since its commit or reached by one that was: $(first_ten < "$work/since.reached")" >&2
  fi
  # A class the record does not know is new, or ran in no full run yet, or was reached by a change on main since the
  # record's commit: nothing says which packs it asks for.
  awk -F '\t' '
    FILENAME == ARGV[1] { changed[$0] = 1; next }
    FILENAME == ARGV[2] { unknown["Fabric.Packs.Tests." $0] = 1; next }
    FILENAME == ARGV[3] {
      if ($0 ~ /^#/ || $1 == "*" || $1 in unknown) { next }
      known[$1] = 1
      count = split($2, used, " ")
      for (i = 1; i <= count; i++) { if (used[i] == "*" || used[i] in changed) { asked[$1] = 1 } }
      next
    }
    { class = "Fabric.Packs.Tests." $0; if (!(class in known) || class in asked) { print } }
  ' "$work/changed.options" "$work/since.reached" "$record" "$work/classes" >> "$work/selected"
fi

# What changed, for the reason: the options, then the test classes' files.
what="$({ cat "$work/changed.options"; sort -u "$work/changed.files" | sed 's/$/.cs/'; } | first_ten)"
reason="${what:-only documentation} changed"
sort -u "$work/selected" "$work/changed.reached" > "$work/result"
if [ ! -s "$work/result" ]; then
  echo "nothing $reason"
  exit 0
fi
echo "selected $reason"
sed 's/^/Fabric.Packs.Tests./' "$work/result"
