#!/usr/bin/env bash
# SPDX-FileCopyrightText: 2026 MeowSharp Development Team
# SPDX-License-Identifier: Apache-2.0

# Reads a commit message or PR text on standard input. Fails if it mentions
# Claude or credits an AI tool. The commit-msg hook and CI both run it.
set -euo pipefail

tools='claude|anthropic|copilot|chatgpt|openai|codex|cursor|gemini|devin|aider|windsurf|opencode'
text=$(cat)

if grep -Eiq 'claude|anthropic' <<< "$text" ||
  grep -Eiq "^[[:space:]]*(co-authored-by|signed-off-by|assisted-by|generated-by):.*($tools)" <<< "$text" ||
  grep -Eiq "(generated|written|authored|created|assisted) (with|by|using) .*($tools|\bAI\b)" <<< "$text"; then
  echo "Remove the mention of Claude or the credit to an AI tool (AI_POLICY.md)." >&2
  exit 1
fi
