#!/usr/bin/env bash
# The verdict of ci.yml's build job, the one check that says a pull request may merge (#987). From the results of the
# plan, fast and tests jobs and what the plan said was owed (build/ci-plan.sh), it fails the job, or passes it with a
# notice naming what was not run and why. It never passes for tests that were owed and did not run: a skipped stage
# that was owed fails like a failed one. The first case that fits decides:
#   the plan job did not succeed                 fails: nothing says what was owed
#   the fast stage did not succeed               fails, on a draft too
#   heavy is draft                               fails: a notice names the stages that were not run, and the error says
#                                                to mark the pull request ready for review. The job must not pass here:
#                                                it is on the same commit as the ready run's, and a required check that
#                                                passed on a draft would let the commit merge untested
#   heavy is kept                                passes: the same diff passed in the run named
#   heavy is run, no shard owed, tests skipped   passes
#   heavy is run, shards owed, tests succeeded   passes
#   anything else                                fails
# Prints check=true to stdout when the test reports are to be checked next (build/tests-all-ran.sh), check=false when
# the job passes without them, and nothing when it fails; the workflow commands go to stderr.
# Usage: build/ci-verdict.sh <plan result> <fast result> <tests result> <heavy> <matrix> <reason> [<kept run>]
set -euo pipefail

if [ "$#" -lt 6 ]; then
  echo "Usage: build/ci-verdict.sh <plan result> <fast result> <tests result> <heavy> <matrix> <reason> [<kept run>]" >&2
  exit 2
fi
plan="$1"
fast="$2"
tests="$3"
heavy="$4"
matrix="$5"
reason="$6"
kept="${7:-}"

fail() {
  echo "::error title=$1::$2" >&2
  exit 1
}

[ "$plan" = success ] || fail plan "The plan job did not pass ($plan), so nothing says which tests this run owes; see the plan job."
[ "$fast" = success ] || fail fast "The fast stage did not pass ($fast); see the fast job."

case "$heavy" in
  draft)
    echo "::notice title=draft::On a draft only the fast stage runs: the test shards and profile jobs were not run." >&2
    fail build "This pull request is a draft: mark it ready for review to run the test shards and the profile jobs."
    ;;
  kept)
    echo "::notice title=unchanged diff::The pull request's diff is as it was when $kept passed; the test shards and profile jobs are not run again." >&2
    echo check=false
    ;;
  run)
    if [ "$matrix" = "[]" ]; then
      [ "$tests" = skipped ] || fail tests "No test shard was owed, yet the tests job did not stay skipped ($tests)."
      echo "::notice title=tests::No test shard is owed: $reason" >&2
    else
      [ "$tests" = success ] || fail tests "A test shard did not pass ($tests); see the test-* jobs."
      [ -z "$reason" ] || echo "::notice title=tests::The test shards ran what this change owes: $reason" >&2
    fi
    echo check=true
    ;;
  *)
    fail plan "The plan job said neither draft, kept nor run of the test shards and profile jobs ('$heavy')."
    ;;
esac
