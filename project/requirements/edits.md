---
artifact: requirements
topic: edits
revised: 2026-12-31
---

# Requirements for edits

## REQ-0013

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [ tests/MeowSharp.EndToEnd.Tests/DiffTests.cs,
  tests/MeowSharp.EndToEnd.Tests/FileChangeTests.cs, ]

A script MUST be able to see the diff of the code and of the diagnostics
between two states of the solution, without writing. A diagnostic that
only moved MUST NOT count as new or gone.

## REQ-0014

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [ tests/MeowSharp.EndToEnd.Tests/ApplyTests.cs,
  tests/MeowSharp.EndToEnd.Tests/ApplyConflictTests.cs,
  tests/MeowSharp.EndToEnd.Tests/FileChangeTests.cs, ]

A change MUST be written whole or not at all, and MUST NOT overwrite a
file that changed since the script read it.

## REQ-0015

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/ApplyEncodingTests.cs]

A written file MUST keep its encoding, byte order mark, and line
endings.

## REQ-0016

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/NamedCodeTests.cs]

A name that fits nothing or several things MUST be an error that lists
names that exist, and a text to replace that isn't there exactly once
MUST be an error.

## REQ-0023

- class: functional
- status: proposed
- revised: 2027-01-01
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/CheckTests.cs]

A command MUST show the errors and warnings that are new since an
earlier point, for edits made with any tool, and nothing when there are
none. An incomplete load MUST NOT look like a clean result.
