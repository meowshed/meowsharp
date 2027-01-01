---
artifact: requirements
topic: scripting
revised: 2026-12-31
---

# Scripting requirements

## REQ-0006

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [ tests/MeowSharp.EndToEnd.Tests/McpTests.cs,
  tests/MeowSharp.EndToEnd.Tests/SessionTests.cs, ]

The MCP server MUST have exactly one tool. It runs C# in a session, and
what one input declares MUST be usable in the next.

## REQ-0007

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/SessionTests.cs]

An input that fails MUST return the line and the reason, and MUST leave
the names of the session as they were.

## REQ-0008

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/RunawayTests.cs]

An endless loop or recursion in the code of a script MUST NOT end or
block the daemon.

## REQ-0009

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/SessionTests.cs]

An answer MUST say when its output was cut and when it uses a variable
from older code.

## REQ-0010

- class: non-functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/SessionMemoryTests.cs]

A closed session MUST free the memory of its code.

## REQ-0011

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/DiagnosticsTests.cs]

A script MUST be able to get the errors and warnings that a build
reports in source files, with the settings, analyzers, and generators of
each project, also for a changed solution that isn't written.

## REQ-0012

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/DiagnosticsTests.cs]

An answer with diagnostics MUST say when an analyzer of the solution is
missing or older than its source, and what NuGet reported.

## REQ-0019

- class: functional
- status: proposed
- revised: 2027-01-01
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/ReferencesTests.cs]

The index of references MUST have every place that Roslyn's own search
finds, and after edits it MUST equal an index made from nothing.

## REQ-0020

- class: functional
- status: proposed
- revised: 2027-01-01
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/CallGraphTests.cs]

The call graph MUST follow interfaces, overrides, and lambdas, MUST tell
steps that are only possible, and MUST name what it didn't follow.

## REQ-0022

- class: functional
- status: proposed
- revised: 2027-01-01
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/McpTests.cs]

An input that didn't compile MUST be correctable without sending all of
it again. An input that may have run MUST NOT be repeated this way.
