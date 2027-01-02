# Changelog

All notable changes to MeowSharp will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- MeowSharp is a .NET tool, and `meowsharp --version` shows its version.
- `meowsharp install` connects the MCP server and the skill to Claude
  Code, Codex, and opencode, `uninstall` removes them, and `doctor`
  finds what is wrong.
- A skill teaches agents to search, analyze, and refactor C# with
  MeowSharp.
- Scripts find, show, and change code by its name with `FindAsync`,
  `SourceAsync`, `ReplaceAsync`, `RewriteAsync`, and `AddFile`.
- `DiffAsync` shows what a changed solution does to the code and the
  diagnostics, and `ApplyAsync` writes it safely.
- `DiagnosticsAsync` gives scripts the errors and warnings of a build.
- An MCP server with one tool, `csharp`, and the command
  `meowsharp run`. Both run C# in a session that remembers earlier
  inputs.
- A daemon that loads a solution and keeps it current.
  `meowsharp status` shows what is loaded, and `meowsharp stop` ends it.
