---
id: SPC-0002
artifact: spec
status: live
revised: 2027-01-01
states:
  [
    REQ-0006,
    REQ-0007,
    REQ-0008,
    REQ-0009,
    REQ-0010,
    REQ-0011,
    REQ-0012,
    REQ-0019,
    REQ-0020,
    REQ-0022,
  ]
---

# Scripts and sessions

## Status

Implemented in `MeowSharp.Daemon/Scripting`. The MCP tool `csharp` and
the command `meowsharp run` use it.

## Scope

How the daemon compiles, runs, and stops C# and what an answer holds.
[SPC-0003](SPC-0003-edits.md) describes diffs and edits. A script can
also write files by other means, without their protection.

## Boundary

Clients send a `RunRequest` and get a `RunResponse`. A script sees
`ScriptGlobals`, .NET, and the public API of Roslyn.

## Behaviour

### Sessions

A session belongs to a solution and a name. Each connection of an MCP
client to its server has one session. `meowsharp run` without a name
remembers nothing. A session closes on a reset, after 30 minutes without
use, and with the daemon.

Each input continues the compilation of the one before it. All of them
load into one collectible context, so closing the session frees them.
Inputs of one session run one at a time, and sessions run in parallel.
An input that fails adds no names, but its effects stay.

After a compile error, the next call of the MCP tool can give `replace`,
a text that the failed input has exactly once. The server puts `code` in
its place and runs the result. Any other input ran at least in part, so
it can't be corrected this way.

C# reads `await (task)` in a block of a script as a call of a method
`await`. It waits for the task here, as it does outside of a block.

`Solution` is the code on disk when the input begins, also for one that
waited for its turn. While the input runs, only `ApplyAsync` renews it.
Between inputs, the session holds no code except in its variables.

An input whose client leaves is told to end, and the session stays.

### Stopping

Scripts run inside the daemon, next to the loaded solution. Before a
script runs, each of its loops, jumps, and bodies gets a check that ends
it when its time is up or the stack is almost full. A class whose fields
run code gets a hidden first field for that. The time is 50 seconds
unless the request says otherwise. It is also the time of everything
that the input starts and leaves behind, which ends at the latest with
the session.

Lambdas that become expression trees get no check, because they hold no
statements.

Code outside the script, such as a long call into Roslyn, stops only if
it got the `Cancellation` token. If it doesn't stop within 3 seconds,
the session is lost and the answer says so. This guards against
mistakes, not against hostile code.

### Answers

An input has a value when it ends in an expression without a semicolon.
A sequence prints one item per line, and a group its key too. Symbols,
syntax, and diagnostics print with their file and line. An answer holds
30,000 characters.

A compile error comes with the members or overloads that exist. Notes
name an incomplete load, cut output, and variables with values from
before the code changed, except numbers and texts. A value is as old as
the oldest one that it was made from. A variable that the input sets
before it reads it isn't named.

### References

`ReferencesAsync` returns an index of every reference to a type or
member in the solution, with its place, the member around it, and how it
is used. It has each place that Roslyn's `FindReferencesAsync` finds and
also those in generated code. Several uses of a member in one line by
the same member and in the same way are one reference. Not in it are the
call of a base constructor that the code doesn't write, and uses by
reflection.

The index has a part for each project. A part is kept in memory and in
the cache until the project or something it depends on changes, like the
diagnostics.

`CallsAsync` returns a call graph over this index. Its steps are the
calls in the code, and the way from a member to what overrides or
implements it, which is only possible and marked so. A constructor also
leads to the initializers that it runs and to the constructor of the
base class. A use of a type from outside possibly leads to its static
constructor. It doesn't go on from a member with more than 20
implementations, or another number that the script gives, and a note
names these members. Code in lambdas and local functions belongs to the
member around it. A script can add steps that only it knows, such as
those of a framework.

### Diagnostics

`DiagnosticsAsync` runs the compiler, the analyzers, and the source
generators of each project with its settings, and returns each
diagnostic once. It differs from a build in these cases:

- A build stops at the first kind of error, such as a syntax error, and
  this goes on, so it can report more.
- Diagnostics of MSBuild itself aren't included. Those of NuGet and
  analyzers that don't load follow the answer as notes.
- `RunAnalyzersDuringBuild` isn't read.

What a project reports is kept while its code, its settings, its
analyzers, and all that it depends on stay the same. After an edit, only
the changed projects and those that depend on them are checked again.

Analyzers from the solution's own directory or build output are loaded
from memory, anew at each load of the solution, and a new build of one
causes a load. A note says when one isn't built or is older than its
source.

### Journal

`MEOWSHARP_JOURNAL` names a file to which the daemon appends each run
with its code, outcome, and times. Without it nothing is recorded.
