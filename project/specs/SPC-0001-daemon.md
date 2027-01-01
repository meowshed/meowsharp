---
id: SPC-0001
artifact: spec
status: live
revised: 2027-01-01
states: [REQ-0001, REQ-0002, REQ-0003, REQ-0004, REQ-0005, REQ-0013]
---

# The daemon and its solutions

## Status

Implemented in `MeowSharp.Daemon` and `MeowSharp.Protocol`. The commands
`status` and `stop` of `MeowSharp` use it.

## Scope

How the daemon starts and ends, how clients talk to it, and how it loads
solutions and keeps them current. [SPC-0002](SPC-0002-scripting.md)
describes running scripts.

## Boundary

Clients use `DaemonConnection` and the messages of `MeowSharp.Protocol`.
Inside the daemon, `SolutionStore` gives out immutable snapshots.

## Behaviour

### Start and end

There is one program, `meowsharp`. Its hidden command `daemon` runs the
daemon, and only that command loads Roslyn. A client that can't connect
starts the daemon and tries again for 20 seconds. The daemon holds a
lock file while it runs. One that finds the lock taken exits at once.

Each user and each build of MeowSharp has a channel of its own, a named
pipe that accepts only the same user. On Unix it is a socket in `/tmp`.

The daemon ends on `stop`, on `SIGTERM`, or after 15 minutes without
connections. `MEOWSHARP_IDLE_SECONDS` changes that time. `SIGINT` and
`SIGHUP` don't end it, because they are meant for the client that
started it.

### Messages

A connection carries requests one after another, each a line of JSON,
and stays open as long as the client wants. Closing it cancels the
running request.

The MCP server keeps one connection. When the daemon has ended and a
request can't be written any more, the server starts a new daemon, sends
the request once more, and adds the note `NEW SESSION`. When the request
was written but no answer came, the code may have run. It isn't sent
again, and the error says so.

### Loading

A path means the file it names, or for a directory the solution in the
nearest directory at or above it, and otherwise the nearest project.
Several candidates in one directory are an error that lists them.

### Staying current

Before each request the daemon compares the files on disk with what it
read. It doesn't watch files, because watchers lose events when many
files change at once.

- When only the text of files changed, it replaces these texts.
- When a C# file was added or removed, it changes the projects above the
  file, if they take every C# file below their directory. They do when
  neither the project file nor a shared file names `Compile` items or
  their defaults, and the files loaded before were all of them.
- When these projects have other rules, or a project file, a shared
  MSBuild file, or the result of a restore changed, it loads the whole
  solution again.

A change of an imported MSBuild file with an unusual name isn't noticed.
A rule in it that leaves out only files that don't exist yet isn't
noticed either.

### Incomplete solutions

An answer lists the failures that MSBuild reports, projects without
references or without a restore, and projects in another language. A
warning of NuGet isn't one of them, although Roslyn calls it a failure.
Any other warning of MSBuild is listed, because Roslyn doesn't tell it
from an error. An additional file that a project lists twice isn't a
problem, because no code is missing.

The same problem of several projects is one line that names them. A
session gets each problem in full once, and then one short line in every
answer.

A solution can leave projects out of its build. Problems of these
projects aren't listed. A note names the projects once in a session, and
`DiagnosticsAsync` of the whole solution leaves them out. The choice is
that of a build without a configuration: Debug, and Any CPU.
