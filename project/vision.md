---
id: vision
artifact: vision
status: live
revised: 2026-12-31
---

# MeowSharp

MeowSharp is a REPL over your .NET code. A daemon keeps projects and
solutions loaded in Roslyn, and coding agents and developers send it C#.
A few lines answer any question static analysis can answer, or make any
change to C# code that a program can express. There is one MCP tool, one
command line, and skills that teach how to use them.

The evidence behind this page is in [research.md](research.md).

## Why

Today an agent has two ways to understand C# code. Text search is cheap,
but it can't tell two methods with the same name apart, follow an
interface, or see data flow. Servers with fixed tools know Roslyn, but
answer only what their authors foresaw. So agents also write throwaway
Roslyn programs, which spend most of their time loading the solution
again.

MeowSharp keeps the solution loaded and lets the agent write the
question. Roslyn's API is public and documented, so there is little new
to learn, and what there is goes into skills. We found no other public
project that does this.

It doesn't replace text search or ordinary edits. Those are as good or
better for a single lookup and a small change. MeowSharp is for
questions about meaning, for the whole solution at once, and for changes
in many places.

## What it does

1. **Search by meaning:** complete references, callers, implementations,
   and overloads, and what a change affects.
2. **Any static analysis on the fly:** control flow, data flow, or an
   analyzer written for this one question. The next call refines it
   without loading anything again.
3. **The errors and warnings of the build:** the same ones
   `dotnet build` reports for the code, with the project's own settings
   and analyzers, custom ones included. They are also available for a
   change that isn't written yet.
4. **Any refactoring or modification:** the script computes the change
   and MeowSharp checks it, shows it, and writes it.
5. **What a change did:** the diff of the code, and the diff of the
   diagnostics: which errors and warnings are new, which are gone, and
   how many stayed. It is there before the change is written and after,
   and also for edits made without MeowSharp, compared with an earlier
   point in the session.

The limit is C# code. In Razor, F#, XAML, and project files a script can
change text, but Roslyn doesn't understand them, and MeowSharp says so.

## Who it is for

| Audience           | Wants                                                                   | What they do today instead                       |
| ------------------ | ----------------------------------------------------------------------- | ------------------------------------------------ |
| AI coding agents   | Exact, complete answers and checked changes across a solution.          | Search text, build, fix, and build again.        |
| .NET developers    | A one-off question or a change across the codebase, from a terminal.    | Write a console program around Roslyn.           |
| Teams with scripts | One script for a migration or a rule, run by a person, an agent, or CI. | Maintain separate analyzers and migration tools. |

## The parts

- **Daemon:** one process that loads the code, follows changes on disk,
  and runs scripts next to the loaded solution, because that is what
  makes them fast. It holds several solutions, and several working
  copies of one repository that share what they have in common. Clients
  start it when it isn't running.
- **Session:** the memory of the REPL. Variables, functions, and types
  from one call are there in the next. A session belongs to one client
  and one working copy, and ends on request or when idle.
- **MCP server:** a thin client with exactly one tool, which runs C# in
  a session.
- **Command line:** a thin client that runs the same C# from an
  argument, a file, or standard input, and manages the daemon.
- **Refactoring library:** changes that agents need again and again,
  such as changing a signature, ready to call. It is built on Roslyn's
  public API, and its source is there to read and adapt. For everything
  else the agent writes its own.
- **Skills:** how to search code with Roslyn, how to analyze it, and how
  to refactor it.
- **Agent setup:** installs the MCP server and the skills into the
  user's coding agents, removes them again, and has a doctor that finds
  out why something doesn't work.

## Dogfooding first

MeowSharp is built with MeowSharp as early as possible: an agent
connected to it changes its own code through its own tool. This sets the
order of work. The first milestone is the thinnest path that makes it
possible, and everything else waits:

1. The daemon loads MeowSharp's own solution and follows its changes.
2. The MCP tool runs C# in a session and returns errors that help.
3. A script reads the errors and warnings of the build.
4. A script changes the code, shows the diffs of code and diagnostics,
   and writes it.
5. A first skill explains steps 2 to 4.

The command line gets only what this path needs, such as starting and
stopping the daemon. From then on, what gets in the way of working on
MeowSharp decides what comes next.

## Quality goals

1. **Never silently incomplete.** An answer says when a project failed
   to load, was not restored, or was skipped, when the output was cut,
   and which target frameworks it covers. An agent believes what it gets
   and may delete "unused" code.
2. **Same as the build.** Diagnostics in source files match
   `dotnet build` in file, line, severity, and text. A test compares the
   two. Errors of MSBuild and NuGet are reported separately.
3. **Always current.** A script sees the files as they are on disk. A
   session says when a value it kept comes from older code.
4. **Safe changes.** Nothing is written unless the call asks for it. A
   change always comes with the diff of the code and of the diagnostics,
   in every project it can affect and not only in the changed files. A
   diagnostic that only moved to another line is not new. A change is
   written whole or not at all, and never over a file that changed in
   the meantime.
5. **Fast after the first load.** Running a small script takes well
   under a second. An edit doesn't load the solution again.
6. **Errors that teach.** A script that doesn't compile returns the
   line, the reason, and the members that do exist.
7. **A daemon that lasts.** Endless loops and recursion in a script end
   with an error. Closed sessions free their memory. The daemon doesn't
   lock the files a build has to write.
8. **A polite guest.** Agent setup changes only its own entries, shows
   what it will change, and leaves nothing behind when removed.

## What it will not do

- It is not a catalog of tools. A new need becomes a skill, a script, or
  a refactoring in the library, not a second MCP tool.
- It is not a language server or an IDE.
- It is not a build system or test runner. `dotnet` builds and tests.
- It is not an agent. It doesn't decide what to change.
- It is not a sandbox. A script runs with the rights of the user who
  started the daemon, and loading a project runs its MSBuild code. Its
  protections are against mistakes, not attacks. Whoever needs isolation
  runs the whole daemon in a container.

## What the choices cost

- **One tool:** it can write, so it can't be marked as read-only, and
  some MCP clients will ask before every query.
- **One process:** a script that uses up the memory or crashes the
  runtime takes every loaded solution with it. The client then starts
  the daemon again, and loading starts over.
- **Raw Roslyn:** agents have to know a large API. If working with it
  shows that they often fail, more helpers are the answer.
- **A REPL:** a session holds memory and can hold old code, which is why
  sessions end and why they say what is out of date.

## Risks

| Risk                                                                         | Mitigation                                                                                            |
| ---------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------- |
| Agents can't write working Roslyn scripts often enough.                      | See it while dogfooding. Improve the errors, the examples in the tool's description, and the helpers. |
| Agents have the tool and don't use it.                                       | Put when and how to use it in the tool's description. Skills add depth and are never required.        |
| Large solutions need more memory than a developer can spare.                 | Share between working copies, end idle sessions, and try real solutions early.                        |
| A new SDK or C# version makes Roslyn report false errors.                    | Update Roslyn with each SDK, and warn when the project uses a newer compiler.                         |
| Loaded code goes stale after an edit, a branch switch, or a package restore. | Check the files before a script runs, and don't rely on file watching alone.                          |
| Approving a tool that runs code becomes a habit, and a script does harm.     | Say plainly what a script can do, keep writing explicit, and accept only clients of the same user.    |
