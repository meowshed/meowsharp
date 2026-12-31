---
id: SPC-0003
artifact: spec
status: live
revised: 2026-12-31
states: [REQ-0013, REQ-0014, REQ-0015]
---

# Diffs and edits

## Status

Implemented in `MeowSharp.Daemon/Changes`. Scripts use it through
`DiffAsync` and `ApplyAsync`.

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

### Comparing

Solutions are compared by their files, so one from before a reload can
be compared with a later one. Files that a build generates are left out.

Diagnostics are compared for the changed projects and those that depend
on them, or for all projects after a reload. An old diagnostic is the
same as a new one with the same message when it is at the line where its
line went, on a line with the same text, or in the same changed stretch.

### Writing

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
