# MeowSharp

Run C# scripts against a loaded .NET codebase, from a coding agent or
the command line.

A daemon keeps your projects and solutions loaded in Roslyn and works as
a REPL over them. An MCP server with a single tool and a command line
both send it C# that searches, analyzes, or changes the code. Agent
skills teach agents how.

MeowSharp is an early experiment: so far it runs C# against a loaded
solution, reports the diagnostics of a build, and writes changes safely.
Read the [vision](project/vision.md) for where it is going, and
[CONTRIBUTING.md](CONTRIBUTING.md) to take part.

After edits with any tool, `meowsharp check` shows the errors and
warnings that are new since `meowsharp check --start`, and nothing when
there are none. A hook of a coding agent can run it after each edit. For
Claude Code, the command is `meowsharp check >&2 || exit 2`, which hands
the errors to the agent.

A script runs with your rights and isn't sandboxed. See the
[security policy](SECURITY.md).

## License

[Apache-2.0](LICENSE)
