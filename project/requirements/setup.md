---
artifact: requirements
topic: setup
revised: 2027-01-02
---

# Requirements for the setup of agents

## REQ-0024

- class: functional
- status: proposed
- revised: 2027-01-02
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/SetupTests.cs]

One command MUST connect the MCP server and the skill to the coding
agents of the user for all projects. The server MUST start without the
environment of a shell.

## REQ-0025

- class: functional
- status: proposed
- revised: 2027-01-02
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/SetupTests.cs]

Removing MUST take away what the setup added and nothing else. A skill
or a server entry that the user changed MUST NOT be replaced or removed
unless the user asks for it.

## REQ-0026

- class: functional
- status: proposed
- revised: 2027-01-02
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/SetupTests.cs]

A command MUST name what keeps MeowSharp from working in an agent: a
missing SDK, a server that is missing or doesn't start, and a skill that
is missing or from another build.
