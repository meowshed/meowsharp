# Testing guidelines

The verification tiers are in [WORKFLOW.md](WORKFLOW.md). Tests use
xUnit on Microsoft.Testing.Platform.

## Test through a script first

A script over a fixture solution is what users run, so it is the default
test. Drive the real daemon code with a real Roslyn workspace, and mock
neither.

| Kind           | Use it for                                                         | Location                          |
| -------------- | ------------------------------------------------------------------ | --------------------------------- |
| Script test    | Anything a script can show: queries, edits, previews, and errors   | `tests/MeowSharp.<Part>.Tests/`   |
| Unit test      | Rules with many cases, and failures that no script can cause       | `tests/MeowSharp.<Part>.Tests/`   |
| End-to-end     | A real daemon process with the real command line and an MCP client | `tests/MeowSharp.EndToEnd.Tests/` |
| Skill examples | Every example script in `skills/`                                  | `tests/MeowSharp.Skills.Tests/`   |

A unit test is right when a rule has more cases than are worth a daemon
each, such as the forms of a declaration, or when the failure needs a
hand inside, such as a disk that fills up between two files. It calls
the class that owns the rule with a real Roslyn solution from
`TestCode`, which takes milliseconds. At least one script test or
end-to-end test still has to show that the rule is in use.

Keep fixture solutions small and hand-written under `tests/fixtures/`. A
test that changes code works on a copy in a temporary directory.

## What a test asserts

- Before you write a test, state in one sentence the regression it
  catches, and write none if the only answer is "the code changed".
- See every new test fail before you accept it, by reverting the fix or
  breaking the assertion.
- Take the expected value from a source independent of the code under
  test, such as a hand-worked example.
- After an edit, assert the full text of the changed files, that they
  compile, and that no other file changed.
- Assert the kind of an error a caller branches on, not its wording. For
  a script error, also assert the line it points to.
- Name a test by the property it checks.
- Write no test of Roslyn's or the framework's own behavior.

## Determinism

- Wait for an event or an answer, never for a fixed time.
- Give each end-to-end test a daemon and a channel of its own, and stop
  the daemon at the end.
- Touch no network in a test. Restore fixtures before the run.
- Fix or delete a flaky test the day it flakes, and never rerun it until
  it passes.

## What a change ships with

| Change                      | Ships with                                                                                          |
| --------------------------- | --------------------------------------------------------------------------------------------------- |
| Project or solution loading | A fixture that shows it, and one that fails to load with a visible report                           |
| Following changes on disk   | A test that changes the file and runs the script again                                              |
| Diagnostics                 | A comparison with `dotnet build` on the same project                                                |
| Diagnostics diff            | Tests of a new, a gone, and a moved diagnostic, and of one in a dependent project                   |
| Sessions                    | Tests that a later call sees earlier values, that stale ones are reported, and that memory is freed |
| Agent setup                 | Install and uninstall on a real configuration file, which ends byte for byte as it began            |
| Script execution            | Tests of success, a compile error, an exception, and cancellation                                   |
| Writing changes             | Tests of the preview, the write, and a conflict that leaves files alone                             |
| Client or protocol behavior | An end-to-end test through both the command line and MCP                                            |
| A skill                     | Its examples running as tests                                                                       |

## Fixing a defect

1. Trace the defect to the mechanism that produced it, and name the
   broken invariant and its owner, before you write fix code.
2. Write a regression test that fails without the fix, for the stated
   reason.
3. Fix the mechanism that owns the invariant, not the call site where
   the symptom appeared, and sweep the other call sites.
4. If a change deliberately ships a narrower fix, say so in the commit
   and link an issue naming the real one.

Name every check you skipped, and why, where you report the checks you
ran.
