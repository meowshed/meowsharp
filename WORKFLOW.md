# MeowSharp workflow

## From issue to implementation

The [project record](project/README.md) describes the implemented system
and its requirements. Use GitHub for unfinished work. Link related
issues by number and keep the same issue open through verification.

- **Feature** tracks a capability from evidence and design to code,
  tests, and acceptance.
- **Bug** records a reproduction, expected behavior, owning mechanism,
  and regression check.
- **Research** records a question, method, findings, and follow-up work.

Use plain titles. Begin with the blocking dependencies, and the
`Addresses` or `Violates` requirements when known. Apply one label from
each of the `type`, `area`, and `priority` axes. The canonical set lives
in [`.github/setup-labels.sh`](.github/setup-labels.sh).

Read the current specification and requirement before changing behavior.
If no specification covers the behavior, agree on the design in the
issue first. Land behavior changes with the updated specification and
requirement test links.

## Branches and verification

Work on a branch based on `main`. Keep each change reviewable and run
the verification tiers locally:

| Command                | When                  | Scope                                                                |
| ---------------------- | --------------------- | -------------------------------------------------------------------- |
| `mise run verify-fast` | During implementation | The build with analyzers, and every test                             |
| `mise run verify`      | Before committing     | C# formatting, `verify-fast`, and Markdown, script and workflow lint |
| `mise run verify-push` | Before pushing        | `verify`, and the audit of dependencies for known vulnerabilities    |

Pull requests run the same tasks on Linux and the contribution check.
The required check is **CI**. `ci.yml` calls one workflow per area:

| Workflow             | What it checks                                             |
| -------------------- | ---------------------------------------------------------- |
| `policies.yml`       | Contribution rules, and Markdown, script and workflow lint |
| `build-and-test.yml` | Formatting, the build, and every test                      |

`nightly.yml` is the only scheduled workflow. It runs the build and
tests on Linux, macOS, and Windows, and the dependency audit. Add a
check that is slow, or that needs a schedule, there and not to `ci.yml`.

## Dogfooding

Until an agent can query and change MeowSharp through MeowSharp, work on
the path to that [comes first](project/vision.md#dogfooding-first). Once
it can, use the tool where it is meant to help: for questions about
meaning, for changes in many places, and to check every change. Write
new files and make small edits with ordinary tools, and then look at
`meowsharp check` or `DiagnosticsAsync`. Besides:

- Run the daemon from an installed build of a commit that passed
  `mise run verify`, not from the working tree, so that a broken change
  can't take away the tool that would fix it. `mise run dogfood`
  installs that build and ends the old daemon, and `.mcp.json` runs it.
  A connected agent gets the new daemon with its next call. Reconnect it
  when the messages between them or the description of the tool changed.
- Each run is recorded in `artifacts/dogfood-journal.jsonl`. Use it to
  see which scripts fail.
- When the tool fails, misleads, or takes more calls than it should,
  open an issue with the script and the answer. Then finish the change
  with ordinary file edits.
- Fix a problem that agents hit repeatedly before adding a feature.

## Commits and pull requests

Follow
[Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/).
Use the scoped form `fix(scope): imperative subject`. The scopes are in
[`.gitmessage`](.gitmessage). Keep the final squash subject within 72
characters, including the GitHub PR suffix. Use one short paragraph of
at most 320 characters in the body explaining the effect and the reason.
Put detailed verification, failures, and the reasons for skipped checks
in PR comments or linked check output.

For each authored commit, use `git commit -S -s` to sign the commit and
add the [DCO sign-off](https://developercertificate.org/). The signature
verifies the commit, and the sign-off certifies your right to contribute
the work and compliance with the [clean-room policy](CLEAN_ROOM.md) and
[AI usage policy](AI_POLICY.md).

Never mention Claude or credit an AI tool in a commit message, or in a
PR title or description. The `commit-msg` hook and CI refuse it.

Use `Refs: #N` for the tracked issue. Add `Closes #N` in the PR
description and final commit when the PR meets the issue's acceptance
criteria. Use `Refs: #N` by itself for partial work.

```text
fix(workspace): reload a project after a package restore

Watch the assets file, so scripts see new references without a restart.

Closes #123
Refs: #123
Signed-off-by: Example Contributor <contributor@example.com>
```

GitHub uses the PR title and description for the squash commit. Before
merging, ensure they read as the final commit message. Squash after
review and the required checks.

## Repository settings

`main` has a ruleset that forbids deletion and force pushes, and
requires linear history, signed commits, a pull request with resolved
threads, and the **CI** check. Merge Queue waits until several people
contribute. The repository allows squash merges only, takes the squash
title and body from the pull request, and deletes merged branches.

## Dependency updates

[Dependabot](.github/dependabot.yml) checks NuGet packages and GitHub
Actions every Monday at 09:00 UTC. It groups minor and patch updates,
and keeps the Roslyn packages in one update. The contribution check
skips its pull requests, so edit the title and description into a proper
squash message before merging one. Every update goes through review and
CI.

Aim to merge a security fix within seven calendar days of the alert. If
a blocker prevents it, record the blocker and next action in the alert
or its pull request.

## Review

Review behavior against the issue and the requirements. Check that the
change fixes the owning mechanism, exercises the affected paths, keeps
the clients thin, follows the [clean-room policy](CLEAN_ROOM.md) and
[AI usage policy](AI_POLICY.md), and updates the record. Report the
first failing checks and the number of cases affected. Distinguish
blocking defects from suggestions and cite the affected file, rule, or
reproduction.

## Releases

MeowSharp follows [Semantic Versioning](https://semver.org/) with a
stage suffix for pre-releases, starting at `0.0.1-pre-alpha`. Each
numeric `X.Y.Z` is used once across all stages. Before 1.0, a release
may break the MCP tool, the script API, or the command line only with an
entry under a `### Breaking` heading in its `CHANGELOG.md` section.

Each release has a milestone named after its tag. Close or move its open
issues before tagging.

[`release.yml`](.github/workflows/release.yml) releases a tag. It tests
on Linux, macOS, and Windows, makes the package, installs and uses it on
each of them, waits for the approval of a maintainer, and then publishes
the package to NuGet and the notes to GitHub.

1. Start the workflow by hand with the version. This dry run does
   everything except the publication:
   `gh workflow run release.yml -f version=0.0.1-pre-alpha`.
2. In a pull request, rename `Unreleased` in `CHANGELOG.md` to
   `[0.0.1-pre-alpha] - <date>` and start a new `Unreleased` above it.
3. After the merge, tag that commit of `main` and push the tag:
   `git tag -s v0.0.1-pre-alpha -m v0.0.1-pre-alpha`, then
   `git push origin v0.0.1-pre-alpha`.
4. Read the notes in the summary of the run and approve the deployment.
5. Install the published package on a machine and run
   `meowsharp doctor`.

NuGet never takes a version back, it only hides one. When a published
release is broken, unlist it and release the next number.

A maintainer sets this up once:

- On nuget.org, a trusted publishing policy for the owner `meowshed`,
  the repository `meowsharp`, the workflow `release.yml`, and the
  environment `nuget`. There is no long-lived key.
- In the repository, the environment `nuget` with maintainers as
  required reviewers and only tags `v*` allowed, and the variable
  `NUGET_USER` with the name of the NuGet account. Without the
  environment, GitHub makes one that needs no approval, so set it up
  before the first tag.
