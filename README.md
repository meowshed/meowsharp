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

A script runs with your rights and isn't sandboxed. See the
[security policy](SECURITY.md).

## License

[Apache-2.0](LICENSE)
