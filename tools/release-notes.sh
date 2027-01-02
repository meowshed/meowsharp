#!/usr/bin/env bash
# SPDX-FileCopyrightText: 2026 MeowSharp Development Team
# SPDX-License-Identifier: Apache-2.0
#
# release-notes.sh <version>: prints the section of the version in CHANGELOG.md.
set -euo pipefail

cd "$(dirname "$0")/.."
notes=$(awk -v start="## [$1]" '/^## / { on = index($0, start) == 1; next } /^\[.*\]: / { on = 0 } on' CHANGELOG.md)
[ -n "${notes//[[:space:]]/}" ] || { echo "CHANGELOG.md has no entries under '## [$1]'." >&2; exit 1; }
printf '%s\n' "$notes"
