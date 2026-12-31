# Coding guidelines

These rules say how MeowSharp's C# code is written. Formatting, style,
and license headers are set in `.editorconfig`, and the build treats
every warning as an error. Review catches a break of the other rules.
Follow the [.NET design guidelines][design] where this file is silent.

## Layers

- Name projects `MeowSharp.<Part>` under `src/`, and their tests
  `MeowSharp.<Part>.Tests` under `tests/`.
- Keep Roslyn and MSBuild references in the daemon's projects. The
  command line and the MCP server know only the daemon's protocol, so
  they start fast and can't grow a second implementation.
- Put behavior both clients need into the daemon, not into each client.
- Define the protocol between client and daemon in one project that both
  sides reference.

## Naming and structure

- Name no type `*Manager`, `*Helper`, or `*Util`, because the name says
  nothing about what it owns.
- Organize by feature, one top-level type per file. Split a file that
  approaches 800 lines.
- Make everything `internal` and `sealed` until a caller needs more. The
  public surface is what scripts can see, and it is an API.
- Document every public member with what the caller passes, gets, and
  can rely on, not with how it works.
- Give a magic number a named constant whose comment says why it has
  that value.
- Add no `TODO` without a linked issue.

## Design economy

- Add a dependency, project, interface, or protocol message only when
  the design requires it.
- Introduce an interface for a second implementation, not for a test.
- Prefer plain code to a clever generic one.
- Delete an obsolete path. A compatibility shim keeps both alive.

## Types

- Model data as immutable records. Replace two properties that are valid
  only together with one type that holds both.
- Take an enum for a parameter that callers would pass as a literal
  `true` or `false`.
- Parse text from a client, a configuration file, or MSBuild into a
  domain type at the boundary, and don't compare string literals after
  it.
- Never silence nullability with `!` unless a comment names the
  invariant that makes it safe.

## Roslyn and workspaces

- Treat a `Solution` as the snapshot it is: take one at the start of a
  request and use it to the end, because `CurrentSolution` can change
  between two reads.
- Compare symbols with `SymbolEqualityComparer`, never with `==`.
- Don't keep a `Compilation`, `SemanticModel`, or `ISymbol` beyond the
  request, because each holds a whole snapshot in memory. Keep an ID or
  a documentation comment ID.
- Check for yourself that a project loaded completely, because an
  unrestored project loads without references and without a failure
  event.
- Never write to disk with `Workspace.TryApplyChanges`. It overwrites
  files that changed in the meantime and breaks SDK-style projects.
- Compile scripts into a collectible load context, never with
  `CSharpScript`, because its assemblies are never freed.
- Use no internal Roslyn API through reflection. Write the refactoring
  on the public API instead.
- Read analyzers and generators from copies, so the daemon doesn't lock
  the files a build has to write.
- Account for every target framework of a project. Each one is a
  separate `Project` with its own `#if` branches.
- Surface every workspace load diagnostic. A project that failed to load
  makes later answers wrong without an error.
- Hold nothing that references a script's assembly after it has run, so
  its load context can be unloaded.

## Async and concurrency

- Take a `CancellationToken` in every async method and pass it on. A
  client that disconnects cancels its script.
- Never block on a task with `.Result` or `.Wait()`, and never write
  `async void`.
- Give every channel and queue a capacity, and say what a full one
  means.
- Name in a comment what makes shared mutable state thread-safe.

## Errors

- Throw for a bug or a broken environment. Return a result for an
  outcome the caller must handle, such as a script that doesn't compile.
- Catch a specific exception. Catch `Exception` only at a boundary that
  isolates a request or a script, and rethrow
  `OperationCanceledException` there.
- Write messages for the agent or person who has to fix the problem:
  what failed, where, and what to do.
- Log an exception once, where it is handled.

## Output and logging

- Write nothing but protocol messages to standard output in the MCP
  server, because any other text breaks the connection. Log to standard
  error or a file.
- Log through `Microsoft.Extensions.Logging` with message templates, not
  interpolated strings.
- Sort before output whatever came from a dictionary or a parallel loop,
  so that the same script gives the same answer.

## Dependencies

- Declare versions in `Directory.Packages.props`, and commit the
  `packages.lock.json` files.
- Justify a new package in the pull request: its license, whether it is
  maintained, and what it brings along.
- Use stable versions only, and one version for all Roslyn packages.
- Pin the SDK in `global.json` and `mise.toml` to the same version, and
  update Roslyn together with it, because an older Roslyn reports false
  errors on newer C# and drops generators built for a newer compiler.

## License headers

Every C# file and script starts with these lines, in its own comment
syntax. `mise run fmt` adds them to C# files.

```csharp
// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0
```

[design]: https://learn.microsoft.com/dotnet/standard/design-guidelines/
