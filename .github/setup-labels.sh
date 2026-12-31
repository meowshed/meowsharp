#!/usr/bin/env bash
# SPDX-FileCopyrightText: 2026 MeowSharp Development Team
# SPDX-License-Identifier: Apache-2.0

# Create the label taxonomy. Run once: bash .github/setup-labels.sh
set -euo pipefail

REPO="${1:-$(gh repo view --json nameWithOwner --jq .nameWithOwner)}"

label() {
  gh label create "$1" --repo "$REPO" --color "$2" --description "$3" --force
}

label "type:design"        "006b75" "Architectural decision, planned feature, or research"
label "type:bug"           "d73a4a" "Live verified defect"

label "area:workspace"     "1d76db" "Project and solution loading, MSBuild, and file changes"
label "area:scripting"     "5319e7" "C# script compilation, execution, and the script API"
label "area:edits"         "f9d0c4" "Code changes, previews, verification, and writing to disk"
label "area:daemon"        "008672" "Daemon lifecycle, sessions, and the client channel"
label "area:cli"           "0e8a16" "The command line"
label "area:mcp"           "0052cc" "The MCP server and its tool"
label "area:agents"        "bf8700" "Installing into coding agents, uninstalling, and the doctor"
label "area:refactorings"  "7057ff" "The library of ready refactorings"
label "area:skills"        "d4c5f9" "Agent skills"
label "area:testing"       "bfdadc" "Tests, fixtures, CI, and release"

label "priority:critical"  "b60205" "Loses or corrupts user code, or blocks other work"
label "priority:high"      "d93f0b" "High-impact correctness or workflow milestone"
label "priority:medium"    "fbca04" "Standard planned work or minor defect"
label "priority:low"       "0e8a16" "Polish or deferred work"
