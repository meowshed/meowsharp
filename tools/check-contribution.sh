#!/usr/bin/env bash
# SPDX-FileCopyrightText: 2026 MeowSharp Development Team
# SPDX-License-Identifier: Apache-2.0

# Checks a pull request's squash text and its commits' sign-offs. The rules are
# in WORKFLOW.md under "Commits and pull requests".
#
# Reads TITLE, BODY, NUMBER, BASE_SHA and HEAD_SHA from the environment.
set -euo pipefail
export LC_ALL=C.UTF-8

here=$(cd "$(dirname "$0")" && pwd)
failed=0
problem() {
  echo "::error::$1"
  failed=1
}

subject='^(feat|fix|perf|docs|refactor|test|chore|build|ci)\([a-z0-9][a-z0-9-]*\)!?: [^ ].+$'
refs='^Refs: #[0-9]+(, #[0-9]+)*$'
closes='^Closes #[0-9]+$'
signoff='^[Ss]igned-[Oo]ff-[Bb]y: .+ <[^<>]+>$'

if ! [[ $TITLE =~ $subject ]] || [[ $TITLE == *. ]]; then
  problem "Use a Conventional Commit PR title with a scope and no final period."
fi
squash="$TITLE (#$NUMBER)"
if ((${#squash} > 72)); then
  problem "Keep the squash subject, including the GitHub PR suffix, within 72 characters."
fi

prose='' footer='' referenced=' ' closed=()
while IFS= read -r line; do
  read -r line <<< "${line//$'\r'/}" || true
  [[ -n $line ]] || continue
  if [[ $line =~ $refs ]]; then
    list=${line#Refs: }
    referenced+="${list//,/} "
  elif [[ $line =~ $closes ]]; then
    closed+=("${line#Closes }")
  elif ! [[ $line =~ $signoff ]]; then
    prose+="${prose:+ }$line"
  fi
  footer=$line
done <<< "${BODY:-}"

if [[ $referenced == ' ' ]] || ! [[ $footer =~ $refs || $footer =~ $signoff ]]; then
  problem "End the PR description with a Refs: #N trailer before any DCO sign-off."
fi
for issue in ${closed[@]+"${closed[@]}"}; do
  [[ $referenced == *" $issue "* ]] || problem "List $issue in the Refs trailer as well."
done
if [[ -z $prose ]] || ((${#prose} > 320)); then
  problem "Write a short squash body of 1-320 characters. Link detailed checks separately."
fi
printf '%s\n%s\n' "$TITLE" "${BODY:-}" | "$here/check-attribution.sh" ||
  problem "The PR title or description mentions Claude or credits an AI tool."

commits=$(git rev-list "$BASE_SHA..$HEAD_SHA")
[[ -n $commits ]] || problem "Could not find the pull request's commits."
for sha in $commits; do
  email=$(git show -s --format=%ae "$sha")
  message=$(git show -s --format=%B "$sha")
  git interpret-trailers --parse <<< "$message" | grep -i '^signed-off-by:' | grep -Fiq "<$email>" ||
    problem "${sha:0:12}: missing Signed-off-by trailer for the commit author."
  "$here/check-attribution.sh" <<< "$message" ||
    problem "${sha:0:12}: mentions Claude or credits an AI tool."
done

exit "$failed"
