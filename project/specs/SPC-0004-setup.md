---
id: SPC-0004
artifact: spec
status: live
revised: 2027-01-02
states: [REQ-0024, REQ-0025, REQ-0026]
---

# Setup of coding agents

## Status

Implemented in `MeowSharp`, in the directory `Setup`.

## Scope

How `install`, `uninstall`, and `doctor` connect MeowSharp to Claude
Code, Codex, and opencode. [SPC-0002](SPC-0002-scripting.md) describes
what the server does.

## Boundary

Without names, the commands are for every agent whose program is in
`PATH`. They print a line for each result and fail when one is a
problem. They change only the settings for all projects of the user.

## Behaviour

### The server

The agent's own command adds the entry `meowsharp`. The entry starts the
`dotnet` that ran `install` with this copy of MeowSharp, both by their
full paths, so it needs no variables. When this copy moves, `install`
has to run again.

An update of a .NET tool moves the copy. For a tool, the entry therefore
starts the program in the directory of the tools, which stays, and sets
`DOTNET_ROOT`, with which that program finds .NET. Only the skill needs
another `install` after an update, and `doctor` says so.

An entry that starts MeowSharp in the same way is replaced or removed.
Any other entry with this name stays unless `--force` is given, and so
does one with more settings, such as a time limit, and a disabled one.
When the old entry is removed and the new one can't be added, the answer
shows the old one.

opencode has no command that removes a server. The entry is cut out of
its settings as text, so comments stay. The object around it stays too,
even when it is empty. opencode reads two files, and the entry goes from
both.

### The skill

The skill is copied to `skills/meowsharp` of Claude Code and opencode,
and to `~/.agents/skills/meowsharp` for Codex. A list of hashes in the
copy tells whether somebody changed it since. A changed skill, and one
that `install` didn't make, stay unless `--force` is given or the text
is that of this build. A link counts as changed, and what it leads to is
never written or deleted.

### The doctor

`doctor` lists the SDKs of the `dotnet` that runs it and starts the
daemon. For each agent, it starts the server with the command from the
agent's settings unless it is disabled, looks for the tool, and compares
the skill with that of this build. It says which command repairs a
problem. It changes nothing.
