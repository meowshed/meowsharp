# Contributing to MeowSharp

Read the [workflow](WORKFLOW.md), the
[clean-room policy](CLEAN_ROOM.md), the [AI usage policy](AI_POLICY.md),
the [code of conduct](CODE_OF_CONDUCT.md), and the relevant part of the
[project record](project/README.md). Report a suspected vulnerability
privately, following the [security policy](SECURITY.md), not in a public
issue.

## Set up the checkout

Install [mise](https://mise.jdx.dev/getting-started.html), then from the
repository root:

```sh
mise trust
mise install
mise run hooks
```

`mise install` provisions the pinned .NET SDK, Node.js for the Markdown
tools, `actionlint`, and `shellcheck`. `mise run hooks` turns on the Git
hooks and the commit message template. Use `mise tasks ls` to list every
task.

Set up [verified commit signing][commit-signing], and sign off your own
commits with `git commit -S -s`.

## Work on an issue

1. Choose an issue or open one using an
   [issue template](.github/ISSUE_TEMPLATE/).
2. Create a branch from `main`. Read the relevant specification and
   requirements.
3. Add the smallest regression check that proves the change, following
   the [coding](CODING_GUIDELINES.md) and
   [testing](TESTING_GUIDELINES.md) guidelines.
4. Record behavior changes in the owning specification under
   `project/specs/`, and in the skill that describes the behavior. Keep
   `README.md` a short front page.
5. Record new authors in [CONTRIBUTORS.md](CONTRIBUTORS.md).
6. Use `mise run verify-fast` while iterating, `mise run verify` before
   committing, and `mise run verify-push` before pushing the change.
7. Open a PR using the [template](.github/pull_request_template.md).
   Save detailed verification in a PR comment or linked check output.

## Editing agent skills

- Keep a skill under `skills/<name>/SKILL.md` short, and put longer
  examples in `skills/<name>/references/`.
- Follow every `csharp` example with a `text` block that holds what it
  prints. `tests/MeowSharp.Skills.Tests` runs the examples of a file in
  order against its `Shop` project and compares.
- Teach what an agent can't know: MeowSharp's own behavior and the
  Roslyn mistakes seen in practice. Don't retell the Roslyn
  documentation.
- Every example script must run. A test runs it against a fixture
  solution.

[commit-signing]:
  https://docs.github.com/en/authentication/managing-commit-signature-verification/about-commit-signature-verification
