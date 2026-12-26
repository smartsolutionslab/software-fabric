#!/usr/bin/env bash
# Formats every C# project under src/ and tests/: bash .github/scripts/format.sh
# CI checks instead of formatting: bash .github/scripts/format.sh --verify-no-changes
#
# On a pull request CI checks only the whitespace of the files the pull request changed:
#   bash .github/scripts/format.sh --verify-no-changes --since <ref>
# The code style needs no second check there: every rule .editorconfig raises to a warning fails the Release build.
# A change to a file that decides the format of all the others (.editorconfig, global.json, this script) still checks
# everything.
#
# dotnet format reads only C# projects and solutions: given build.proj (a traversal project) it formats nothing and
# succeeds, and Solution.slnx lists only the projects present at generation. So the projects are found the way
# build.proj finds them and listed in a throwaway solution.
set -euo pipefail

cd "$(dirname "$0")/../.."
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

since=""
arguments=()
while (($# > 0)); do
  case "$1" in
    --since)
      if [[ -z "${2:-}" ]]; then
        echo "format.sh: --since needs a git ref." >&2
        exit 2
      fi
      since="$2"
      shift 2
      ;;
    *)
      arguments+=("$1")
      shift
      ;;
  esac
done

if [[ -n "$since" ]]; then
  base="$(git merge-base "$since" HEAD)" || {
    echo "format.sh: $since and HEAD have no common commit here; fetch $since, or run without --since." >&2
    exit 2
  }
  # Written to a file first: a git that fails inside <(...) would look like a change without files.
  git diff --name-only -z "$base" -- ':(glob)**/.editorconfig' global.json .github/scripts/format.sh > "$work/everything"
  if [[ -s "$work/everything" ]]; then
    echo "format.sh: $(tr '\0' ' ' < "$work/everything")changed since $since, so everything is checked."
  else
    git diff --name-only -z --diff-filter=d "$base" -- 'src/*.cs' 'tests/*.cs' > "$work/changed"
    git ls-files --others --exclude-standard -z -- 'src/*.cs' 'tests/*.cs' >> "$work/changed"
    files=()
    while IFS= read -r -d '' file; do
      files+=("$file")
    done < "$work/changed"
    if ((${#files[@]} == 0)); then
      echo "format.sh: no C# file under src/ or tests/ changed since $since."
      exit 0
    fi
    echo "format.sh: the whitespace of the ${#files[@]} C# file(s) changed since $since."
    # --folder reads the files as they are, without loading a project.
    dotnet format whitespace . --folder --include "${files[@]}" ${arguments[@]+"${arguments[@]}"}
    exit 0
  fi
fi

dotnet new sln --name format --format slnx --output "$work" >/dev/null
find "$PWD/src" "$PWD/tests" -name '*.csproj' -not -path '*/bin/*' -not -path '*/obj/*' -print0 \
  | sort -z \
  | xargs -0 dotnet sln "$work/format.slnx" add >/dev/null
dotnet format "$work/format.slnx" ${arguments[@]+"${arguments[@]}"}
