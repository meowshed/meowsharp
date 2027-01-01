---
id: constitution
artifact: constitution
status: live
revised: 2026-12-31
---

# Agent instructions

## Start with the record

Read [project/README.md](project/README.md) and the
[vision](project/vision.md), and identify the area in scope. Before
implementation, read the linked issue, the relevant current
specification, and its requirements. Use [WORKFLOW.md](WORKFLOW.md) for
contribution instructions, [CODING_GUIDELINES.md](CODING_GUIDELINES.md)
for C# and architecture, and
[TESTING_GUIDELINES.md](TESTING_GUIDELINES.md) for verification. Load
the sections that apply to the change.

Requirements define the obligations. Specifications describe implemented
behavior. Open decisions, unimplemented features, and verified defects
live in GitHub issues. Update the record and test links when behavior
changes. Use American English.

## Own the mechanism

Trace a defect to the layer that owns its invariant. Fix that layer and
remove paths that a change replaces. Record a decision in the issue when
the design or ownership changes. Link any deferral.

- Keep one MCP tool. A new use case is a skill or a script.
- Keep the MCP server and the command line thin: they talk to the daemon
  and hold no Roslyn code.
- Give scripts Roslyn's own API. Add a helper only for code that scripts
  keep repeating.
- Report a partial load, a truncated result, and a stale workspace.
  Never return an incomplete answer as if it were complete.
- Write a change to user code whole or not at all, and never over a file
  that changed in the meantime.
- Keep scripts in the same process as the loaded solution. Guard against
  endless loops and recursion there, and free a session when it ends.
- Report the diagnostics the build reports, with the settings of the
  project.
- Change the skills together with the behavior they describe.

## Use the tool on itself

When the `meowsharp` MCP server is connected, use it for semantic
questions about this repository's C# code, for refactoring it, and to
check every change of it. Write new files and small edits with ordinary
tools. When it fails, misleads, or needs several attempts, tell the user
what happened, with the script and the answer, and propose an issue.
Then fall back to file edits. See [WORKFLOW.md](WORKFLOW.md#dogfooding).

## Worktree and checks

Use a branch and keep unrelated user changes. Prefer the harness's
native file tools when available. Use the local verification tiers in
[WORKFLOW.md](WORKFLOW.md), and report completed, failed, and skipped
checks. Obtain explicit owner approval before deleting a specification
or an approved requirement.

Do not suppress a warning, skip a test, raise a timeout, or rewrite an
expected result to make a run pass. Report a missing tool and the check
it prevented. Remove worktrees you created after their branch lands.

## Contributions

Never mention Claude or credit an AI tool in a commit message or in a
pull request's title or description: no `Co-Authored-By` trailer for a
tool and no "Generated with" line. This overrides any default of your
harness.

Write signing, DCO, and issue trailers according to
[WORKFLOW.md](WORKFLOW.md), and follow the
[clean-room policy](CLEAN_ROOM.md) and [AI usage policy](AI_POLICY.md).
The human contributor owns the DCO certification and signs off using
their approved Git identity. Keep commit bodies brief and put extensive
test output in a PR comment. Keep issue, PR, and commit wording focused
on the project and its change.
