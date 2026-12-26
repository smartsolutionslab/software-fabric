#!/usr/bin/env bash
# Claims the next eligible issue of a lane (board protocol, docs/adr), or the one issue named.
# Usage: next.sh <lane> <executor> [issue]
# Prints "<issue> <branch>" and exits 0, or exits 3 when the lane has nothing eligible.
# A named issue is claimed only if it is eligible in the lane; otherwise next.sh exits 1 with the reason, and never
# falls back to another issue.
# Eligible: open, labelled agent:ready and lane:<lane>, no assignee, not claimed, blocked or escalated (needs:*): an
# escalation no owner had capacity for keeps agent:ready and has no assignee, but still waits for a developer. An issue
# whose "## Depends on" section names an issue that is not closed (#12, owner/repo#34) waits for it too, so agent:ready
# may be set up front. One whose "## Waits on" section has text waits on something outside the repository (a release
# upstream, say) until that section is emptied or removed.
# The list is a snapshot, so each candidate is read again before its claim and once more after it: an issue assigned,
# closed or escalated meanwhile, or one that began to wait, is not claimed, or is given straight back.
# The branch is the lock: a claim commit pushed onto a new branch, or onto a parked one, succeeds for one agent only.
# Exit 1 means a claim failed for another reason (printed); it is not an empty lane.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

lane="$1"
executor="$2"
named="${3:-}"

# Returns 0 when the issue, read now, is eligible in the lane and waits on nothing, 2 when it is not, 1 when it could
# not be read. What it waits on is printed. The dependencies, one read each, are asked for last.
claimable() {
  local state waits waiting
  state="$(board_issue "$1")" || return 1
  jq -e --arg lane "$lane" "$board_eligible_jq" <<< "$state" > /dev/null || return 2
  waits="$(jq -r "$board_waits_on_jq" <<< "$state")" || return 1
  if [ -n "$waits" ]; then
    echo "Not claiming #$1: it waits on: $waits" >&2
    return 2
  fi
  waiting="$(board_open_dependencies "$state")" || return 1
  if [ -n "$waiting" ]; then
    echo "Not claiming #$1: its dependencies are not closed: ${waiting//$'\n'/, }." >&2
    return 2
  fi
}

# Returns 0 when claimed, 2 when another agent holds or just took the issue, 1 when nothing was claimed for another
# reason, 4 when the branch is held but recording the claim on the issue failed.
claim() {
  local issue="$1" branch base outcome
  outcome=0
  claimable "$issue" || outcome=$?
  [ "$outcome" -eq 0 ] || return "$outcome"
  branch="$(board_branch_for "$issue")" || return 1
  if [ -n "$branch" ]; then
    base="$(board_fetch "$branch")" || return 1
    board_parked "$base" || return 2
  else
    branch="agent/$issue"
    base="$(board_fetch "$(board_default_branch)")" || return 1
  fi
  outcome=0
  board_mark "$branch" "$base" "chore(board): claim #$issue

Agent-Executor: $executor" || outcome=$?
  [ "$outcome" -eq 0 ] || return "$outcome"

  claimable "$issue" || outcome=$?
  if [ "$outcome" -eq 1 ]; then
    echo "The branch $branch is held, but #$issue could not be read again to confirm the claim (above)." >&2
    return 4
  fi
  if [ "$outcome" -ne 0 ]; then
    if ! board_park "$issue" "No longer eligible once claimed: assigned, closed, escalated or waiting meanwhile."; then
      echo "The branch $branch is held, but #$issue stopped being eligible and giving it back failed (above)." >&2
      return 4
    fi
    return 2
  fi

  # Called as `claim || outcome=$?`, so errexit is off in here: every step's failure is checked explicitly.
  if ! { board_add_label "$issue" agent:claimed &&
    board_status "$issue" Claimed &&
    board_executor "$issue" "$executor" &&
    board_comment "$issue" "<!-- board:claim -->
Claimed by \`$executor\` on branch \`$branch\`. The claim lapses after ${BOARD_LEASE_HOURS} h without a push."; }; then
    echo "The branch $branch is held, but recording the claim on #$issue failed (above). Work the issue or give it back with release.sh." >&2
    return 4
  fi
  echo "$issue $branch"
}

# Why the named issue is not eligible in the lane, as one sentence, or nothing when it is.
ineligible_jq='[.labels[].name] as $names
  | if has("pull_request") then "it is a pull request"
    elif .state != "open" then "it is closed"
    elif (.assignees | length) > 0 then "it is assigned to \([.assignees[].login] | join(", "))"
    elif ($names | index("agent:ready")) == null then "it is not labelled agent:ready"
    elif ($names | index("lane:" + $lane)) == null then "it is not in lane \($lane)"
    elif ($names | index("agent:blocked")) != null then "it is labelled agent:blocked"
    elif any($names[]; startswith("needs:")) then "it is escalated (\([$names[] | select(startswith("needs:"))] | join(", ")))"
    elif ($names | index("agent:claimed")) != null then "it is already claimed (agent:claimed)"
    else empty end'

if [ -n "$named" ]; then
  if ! [[ "$named" =~ ^[1-9][0-9]*$ ]]; then
    echo "Not claiming $named: it is not an issue number." >&2
    exit 1
  fi
  if ! state="$(board_issue "$named")" || [ -z "$state" ]; then
    echo "Not claiming #$named: it could not be read (above)." >&2
    exit 1
  fi
  reason="$(jq -r --arg lane "$lane" "$ineligible_jq" <<< "$state")"
  if [ -n "$reason" ]; then
    echo "Not claiming #$named: $reason." >&2
    exit 1
  fi
  if ! waits="$(jq -r "$board_waits_on_jq" <<< "$state")"; then
    echo "Not claiming #$named: its body could not be read." >&2
    exit 1
  fi
  if [ -n "$waits" ]; then
    echo "Not claiming #$named: it waits on: $waits" >&2
    exit 1
  fi
  if ! waiting="$(board_open_dependencies "$state")"; then
    echo "Not claiming #$named: its dependencies could not be read (above)." >&2
    exit 1
  fi
  if [ -n "$waiting" ]; then
    echo "Not claiming #$named: its dependencies are not closed: ${waiting//$'\n'/, }." >&2
    exit 1
  fi
  outcome=0
  claim "$named" || outcome=$?
  case "$outcome" in
    0) exit 0 ;;
    2) echo "Not claiming #$named: another agent holds agent/$named, or it stopped being eligible meanwhile." >&2 ;;
    4) ;;
    *) echo "Claiming #$named failed; nothing was claimed." >&2 ;;
  esac
  exit 1
fi

listed="$(board_issues "labels=$(board_uri "agent:ready,lane:$lane")")"
candidates="$(jq -r --arg lane "$lane" "map(select(($board_eligible_jq) and ([.labels[].name] | index(\"agent:claimed\") | not)))
  | sort_by(.number) | .[].number" <<< "$listed")"

while read -r issue; do
  [ -n "$issue" ] || continue
  candidate="$(jq -c --argjson number "$issue" '.[] | select(.number == $number)' <<< "$listed")"
  if ! waits="$(jq -r "$board_waits_on_jq" <<< "$candidate")"; then
    echo "The body of #$issue could not be read; nothing was claimed." >&2
    exit 1
  fi
  if [ -n "$waits" ]; then
    echo "Skipping #$issue: it waits on: $waits" >&2
    continue
  fi
  if ! waiting="$(board_open_dependencies "$candidate")"; then
    echo "The dependencies of #$issue could not be read (above); nothing was claimed." >&2
    exit 1
  fi
  if [ -n "$waiting" ]; then
    echo "Skipping #$issue: its dependencies are not closed: ${waiting//$'\n'/, }." >&2
    continue
  fi
  outcome=0
  claim "$issue" || outcome=$?
  case "$outcome" in
    0) exit 0 ;;
    2) continue ;;
    4) exit 1 ;;
    *)
      echo "Claiming #$issue failed; nothing was claimed." >&2
      exit 1
      ;;
  esac
done <<< "$candidates"

echo "No eligible issue in lane $lane." >&2
exit 3

