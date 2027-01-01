---
id: SPC-0003
artifact: spec
status: live
revised: 2026-12-31
states: [REQ-0013, REQ-0014, REQ-0015, REQ-0016]
---

# Diffs and edits

## Status

Implemented in `MeowSharp.Daemon/Changes`. Scripts use it through
`DiffAsync` and `ApplyAsync`, and through helpers that find and change
code by its name.

## Scope

How a script compares two states of the code and writes a changed
solution. Ready-made refactorings aren't covered.

## Boundary

A script passes solutions and gets a `ChangeReport`, which prints as a
summary, the diagnostics, and a unified diff.

## Behaviour

### Origin of a change

Roslyn doesn't tell what a changed solution was made from. Each snapshot
therefore carries a marker that its changes inherit. With it, a change
is what the script did, and edits that others made since are neither
part of it nor undone. A snapshot keeps the texts as they were.

### Code by name

`FindAsync`, `SourceAsync`, `ReplaceAsync`, and `RewriteAsync` take the
name of a type or member, with as much of its namespace and as many of
its parameters as it takes to be unique. `Order.Order` is a constructor.
All but `FindAsync` also take the path of a file. `SourceAsync` names
the generated parts of a type without their code, unless there are no
others.

`ReplaceAsync` changes a text inside the named declaration only, and
`RewriteAsync` the whole declaration with its comments. `AddFile` adds a
file to the nearest project above it. Each returns a changed solution
and takes one to continue from, so several edits become one change. In a
file with mixed line endings, the changed declaration gets those of
Unix.

### Comparing

Solutions are compared by their files, so one from before a reload can
be compared with a later one. Files that a build generates are left out.

Diagnostics are compared for the changed projects and those that depend
on them, or for all projects after a reload. An old diagnostic is the
same as a new one with the same message when it is at the line where its
line went, on a line with the same text, or in the same changed stretch.

### Writing

Syntax that a script builds has no spaces and can have long names.
Before any diff or write, the parts that Roslyn's factories and editors
mark are simplified and formatted, and the code around them stays as it
is.

`ApplyAsync` writes only documents. It refuses a change of references or
options, because these belong in the project file. A new file needs no
entry in an SDK-style project. In a project that lists its files, it has
to be added by hand.

New contents go to temporary files first. When every target still has
the content that the change was made from, they take their places, and a
failure brings the old files back. If the process ends in that moment, a
part of the change can remain.

A file keeps its encoding and line endings, and a new file takes those
of another file of its project. A file that isn't UTF-8 is refused,
because its text can't be turned back into its bytes.
