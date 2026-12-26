#!/usr/bin/env bash
# The verdict of ci.yml's build job, the one check that says a pull request may merge (#987). From the results of the
# plan, fast, tests, profiles and profile jobs, what the plan said was owed (build/ci-plan.sh) and the profiles the
# change affects (build/complete-profiles.sh), it fails the job, or passes it with a notice naming what was not run and
# why. It never passes for tests or profiles that were owed and did not run: GitHub counts a skipped check as passed, so
# this job is what sees that a stage that was owed was skipped (#986). The first case that fits decides:
#   the plan job did not succeed                 fails: nothing says what was owed
#   the fast stage did not succeed               fails, on a draft too
#   the profiles job did not succeed, or listed  fails, on a draft too: nothing says which profiles are affected
#     no JSON list of names
#   heavy is draft                               fails: a notice names the stages that were not run, and the error says
#                                                to mark the pull request ready for review. The job must not pass here:
#                                                it is on the same commit as the ready run's, and a required check that
#                                                passed on a draft would let the commit merge untested
#   heavy is kept                                passes: the same diff passed in the run named
#   heavy is run                                 passes when the tests job succeeded, or was skipped and no shard is
#                                                owed, and the profile job succeeded, or was skipped and no profile is
#                                                affected; a matrix job succeeds only when every one of its jobs did
#   anything else                                fails
# Prints check=true to stdout when the test reports are to be checked next (build/tests-all-ran.sh), check=false when
# the job passes without them, and nothing when it fails; the workflow commands go to stderr.
# Every argument is required, so a result the workflow forgets to pass is refused; one that is empty is a job that never
# reported. <kept run> is empty unless heavy is kept.
# Usage: build/ci-verdict.sh <plan result> <fast result> <tests result> <heavy> <matrix> <reason> <kept run> \
#                            <profiles result> <affected profiles> <profile result>
set -euo pipefail

if [ "$#" -ne 10 ]; then
  echo "Usage: build/ci-verdict.sh <plan result> <fast result> <tests result> <heavy> <matrix> <reason> <kept run> <profiles result> <affected profiles> <profile result>" >&2
  exit 2
fi
plan="$1"
fast="$2"
tests="$3"
heavy="$4"
matrix="$5"
reason="$6"
kept="$7"
profiles="$8"
affected="$9"
profile="${10}"

fail() {
  echo "::error title=$1::$2" >&2
  exit 1
}

[ "$plan" = success ] || fail plan "The plan job did not pass ($plan), so nothing says which tests this run owes; see the plan job."
[ "$fast" = success ] || fail fast "The fast stage did not pass ($fast); see the fast job."
[ "$profiles" = success ] || fail "profile CI" "The profiles job did not pass ($profiles), so nothing says which profiles this change affects; see the profiles job."
list='^\[("[A-Za-z0-9._-]+"(,"[A-Za-z0-9._-]+")*)?\]$'
[[ $affected =~ $list ]] || fail "profile CI" "The profiles job did not say which profiles this change affects ('$affected')."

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
    if [ "$affected" = "[]" ]; then
      [ "$profile" = skipped ] || fail "profile CI" "No profile was owed, yet the profile job did not stay skipped (${profile:-no result})."
      echo "::notice title=profile CI::No profile job is owed: the change affects no profile." >&2
    else
      [ "$profile" = success ] || fail "profile CI" "An affected profile did not pass (${profile:-no result}); see the profile-* jobs."
    fi
    echo check=true
    ;;
  *)
    fail plan "The plan job said neither draft, kept nor run of the test shards and profile jobs ('$heavy')."
    ;;
esac
