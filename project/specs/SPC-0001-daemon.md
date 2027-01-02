---
id: SPC-0001
artifact: spec
status: live
revised: 2027-01-01
states:
  [
    REQ-0001,
    REQ-0002,
    REQ-0003,
    REQ-0004,
    REQ-0005,
    REQ-0017,
    REQ-0018,
    REQ-0021,
  ]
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

Each user and each build of MeowSharp has a channel of its own, so that
a client never talks to a daemon with other code. The channel is a named
pipe that accepts only the same user. On Unix it is a socket in `/tmp`.

The daemon ends on `stop`, on `SIGTERM`, or after 15 minutes without
connections. `MEOWSHARP_IDLE_SECONDS` changes that time. `SIGINT` and
`SIGHUP` don't end it, because they are meant for the client that
started it.

### Memory

A solution without a session is unloaded after 30 minutes without a
request. The next request opens it again, from the cache when that is
on. When no request came for a minute, the daemon also returns the
memory that nothing needs to the system. `status` shows the memory of
the process.

### Messages

A connection carries requests one after another, each a line of JSON,
and stays open as long as the client wants. Closing it cancels the
running request.

The MCP server keeps one connection. When the daemon has ended and a
request can't be written any more, the server starts a new daemon and
sends the request once more. When the request was written but no answer
came, the code may have run. It isn't sent again, and the error says so.

The daemon says with each answer whether the session is new. When the
server had used it before, the answer gets the note `NEW SESSION`,
whatever ended the session.

When .NET ends the daemon because of a failure, the error of the client
has the first line of what .NET said. The log of the next daemon has the
rest.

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
- When these projects have other rules, it loads the whole solution
  again. It also does when a project file, a shared MSBuild file, the
  result of a restore, or an assembly or analyzer that a project refers
  to changed, or when a loaded file that isn't C# is gone.
- The same happens when an `.editorconfig` or a file for a pattern of
  `AdditionalFiles` or the Razor SDK comes or goes. For a pattern of
  `Compile` or `AdditionalFiles` outside of the project, it looks where
  the pattern starts.

A file that comes while the solution loads is taken in at the next
request. Directories named `bin` and `obj` next to a project or in
`artifacts` are build output and left out. So are `node_modules`,
`TestResults`, hidden directories, and those that can't be read.

A change of an imported MSBuild file with an unusual name isn't noticed.
A rule in it that leaves out only files that don't exist yet isn't
noticed either. Nor is a pattern that gets its start from a property.

### Cache

What MSBuild said about a solution that loaded without problems is kept
in the user's data directory. A new daemon opens the solution from there
when all of this is as it was:

- the time and size of each project file, each shared file, the result
  of each restore, each analyzer, and every file that can be imported in
  the repository or, without one, in the directory of the solution;
- the installed SDKs, the build of MeowSharp, and the environment
  variables that MSBuild, .NET, and NuGet read;
- the files that a build generates, which have to exist.

C# files that were added, removed, or changed since then are taken in as
if the daemon had run all the time. An import from outside the
repository isn't noticed.

The diagnostics of each project are kept too, under a name made from the
content of its files, its settings, its references and analyzers, and
the same of every project it depends on. An assembly counts by the ID
that the compiler gave it. They aren't kept when an analyzer failed or
changed after the daemon started. A diagnostic from the cache has its
final message and no format, and one in generated code has no syntax
tree.

Each entry has a checksum, and a damaged one is ignored. Entries that
weren't used for 30 days are deleted, and the oldest ones above 2 GB.
`MEOWSHARP_CACHE` names another directory, or switches the cache off
with `off`.

### Incomplete solutions

An answer lists the failures that MSBuild reports, projects without
references or without a restore, packages that a project file names and
the last restore didn't bring, and projects in another language. A
package with a condition or in a shared file isn't checked. A warning of
NuGet isn't one of them, although Roslyn calls it a failure. Any other
warning of MSBuild is listed, because Roslyn doesn't tell it from an
error. An additional file that a project lists twice isn't a problem,
because no code is missing.

The same problem of several projects is one line that names them. A
session gets each problem in full once, and then one short line in every
answer.

A solution can leave projects out of its build. Problems of these
projects aren't listed. A note names the projects once in a session, and
`DiagnosticsAsync` of the whole solution leaves them out. The choice is
that of a build without a configuration: Debug, and Any CPU.

An analyzer whose file doesn't exist, such as one of the solution before
its first build, is left out, because Roslyn's searches fail on it. The
answer names the file and says to build. When the file appears, the
solution is loaded again.
