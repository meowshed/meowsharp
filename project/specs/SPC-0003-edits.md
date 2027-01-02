---
id: SPC-0003
artifact: spec
status: live
revised: 2027-01-01
states: [REQ-0013, REQ-0014, REQ-0015, REQ-0016, REQ-0023]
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
Every name that a message lists is accepted. All but `FindAsync` also
take the path of a file. `SourceAsync` names the generated parts of a
type without their code, unless there are no others.

`ReplaceAsync` changes a text inside the named declaration only, and
`RewriteAsync` the whole declaration with its comments. `AddFile` adds a
file to the nearest project above it. Each returns a changed solution
and takes one to continue from, so several edits become one change. In a
file with mixed line endings, the changed declaration gets those of
Unix.

Directives above a declaration, such as `#endif`, aren't part of it. A
field that is declared together with others is changed with
`ReplaceAsync` only, and `AddFile` takes only C# files.

### Comparing

Solutions are compared by their files, so one from before a reload can
be compared with a later one. Files that a build generates are left out.

Diagnostics are compared for the changed projects and those that depend
on them, or for all projects after a reload. An old diagnostic is the
same as a new one with the same message when it is at the line where its
line went, on a line with the same text, or in the same changed stretch.

### Checking edits made elsewhere

`meowsharp check` shows the errors and warnings that are new since an
earlier point, for edits made with any tool. `check --start` makes the
code as it is now that point. It stays the same until the next
`--start`, so an error is shown until it is fixed. Each solution has one
point. It is kept in the cache, or in the daemon when the cache is off.

The point has no code, only what the diagnostics said, in which file,
and on a line with which text. A diagnostic is an old one when one with
the same words was on a line with the same text, or else in the same
file. So one that replaces another with the same words in one file isn't
found.

A check prints nothing and succeeds when nothing is new. It fails on new
errors and warnings, and on an incomplete load, which it names. Without
an earlier point, it says so and makes one. A new message of the build,
such as an analyzer that is older than its source, is shown but doesn't
fail the check.

### Writing

Syntax that a script builds has no spaces and can have long names.
Before any diff or write, the parts that Roslyn's factories and editors
mark are simplified and formatted, and the code around them stays as it
is.

`ApplyAsync` writes only documents. It refuses what would be lost,
because no file holds it: a change of references or options, a new name
of a document or an assembly, a file removed from only one target
framework, and a change of a file that a build makes. A new file needs
no entry in an SDK-style project. In a project that lists its files, it
has to be added by hand.

New contents go to temporary files first. Each target is compared with
the content that the change was made from right before it is replaced,
and a copy of it is kept until all are done. A failure brings the old
files back, and the answer names any for which that fails, with the
place of its copy. If the process ends in that moment, a part of the
change can remain.

Two paths to one file, through a link, are written once. A link stays a
link, and deleting it leaves its target.

A file keeps its encoding and line endings, and a new file takes those
of another file of its project. A file that isn't UTF-8 is refused,
because its text can't be turned back into its bytes.
