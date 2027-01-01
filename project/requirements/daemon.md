---
artifact: requirements
topic: daemon
revised: 2027-01-01
---

# Daemon requirements

## REQ-0001

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/LifecycleTests.cs]

Every command except `stop` MUST start the daemon when it isn't running,
and clients that start at once MUST end up with one daemon.

## REQ-0002

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [ tests/MeowSharp.EndToEnd.Tests/LifecycleTests.cs,
  tests/MeowSharp.EndToEnd.Tests/IdleTimerTests.cs, ]

The daemon MUST end after a time without commands and connections, and
MUST NOT end while a client is connected.

## REQ-0003

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/FreshnessTests.cs]

A request MUST see the code as it is on disk when the request begins.

## REQ-0004

- class: functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/FreshnessTests.cs]

An answer MUST name each project that didn't load completely, and why.

## REQ-0005

- class: non-functional
- status: proposed
- revised: 2026-12-31
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/FreshnessTests.cs]

A build of a loaded solution MUST work while the daemon runs.

## REQ-0017

- class: functional
- status: proposed
- revised: 2027-01-01
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/McpTests.cs]

A call through the MCP server MUST work after the daemon ended, and its
answer MUST say that earlier variables are gone. Code that may have run
already MUST NOT be sent again.

## REQ-0018

- class: functional
- status: proposed
- revised: 2027-01-01
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/CacheTests.cs]

An answer that uses results of an earlier daemon MUST be the one that a
daemon without them gives. A damaged result MUST be ignored.

## REQ-0021

- class: non-functional
- status: proposed
- revised: 2027-01-01
- verification: behavioural
- tests: [tests/MeowSharp.EndToEnd.Tests/SessionCloseTests.cs]

The daemon MUST free a solution that no session uses, and the next
request MUST load it again.
