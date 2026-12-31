---
id: index
artifact: index
status: live
revised: 2026-12-31
---

# MeowSharp project record

What MeowSharp is obliged to do and how its implemented parts behave.
Code lives under `src/`, tests under `tests/`, and agent skills under
`skills/`. Repository guidelines live at the root. Open design
decisions, unimplemented features, and live defects are tracked as
[GitHub issues](https://github.com/meowshed/meowsharp/issues).

Specifications describe only the implemented system. Requirements state
what must hold.

| Kind          | Where                                                         | Identifier | Lifetime |
| :------------ | :------------------------------------------------------------ | :--------- | :------- |
| Vision        | [`vision.md`](vision.md)                                      | named      | living   |
| Research      | [`research.md`](research.md)                                  | named      | record   |
| Specification | `specs/SPC-NNNN-<topic>.md`                                   | `SPC-NNNN` | living   |
| Requirement   | `requirements/<topic>.md`                                     | `REQ-NNNN` | record   |
| Open work     | [GitHub Issues](https://github.com/meowshed/meowsharp/issues) | `#N`       | tracker  |

Take the next free number for a new identifier, and never reuse one.

## Requirements

A requirement is a `## REQ-NNNN` section inside its topic file. The
maintainer approves it. A requirement that no longer holds becomes
`withdrawn` or `superseded` and stays in the file.

```markdown
---
artifact: requirements
topic: scripting
revised: YYYY-MM-DD
---

# Scripting requirements

## REQ-NNNN

- class: functional
- status: approved
- revised: YYYY-MM-DD
- verification: behavioural
- tests: [tests/MeowSharp.Scripting.Tests/CancellationTests.cs]

One obligation, with MUST or MUST NOT.

Why it holds, when that isn't evident.
```

- `class` is `functional` or `non-functional`.
- `status` is `proposed`, `approved`, `withdrawn`, or `superseded`.
- `verification` is `behavioural` (a test runs it), `static` (a check
  reads the code), or `judgement` (a person decides; replace `tests`
  with `verifier: person`).
- `tests` lists the paths of the tests that verify an implemented
  requirement.

## Specifications

A specification starts with this front matter, where `states` lists the
requirements it covers:

```markdown
---
id: SPC-NNNN
artifact: spec
status: live
revised: YYYY-MM-DD
states: [REQ-NNNN]
---
```

It has these sections:

- **Status:** what is implemented, and the modules that own it.
- **Scope:** what the specification covers, and which one covers the
  rest.
- **Boundary:** what callers may rely on.
- **Behaviour:** what the system does today.
