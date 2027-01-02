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

## Set up

MeowSharp needs the .NET SDK of version 11. It will be a .NET tool:

```sh
dotnet tool install --global MeowSharp --prerelease
meowsharp install
```

There is no release yet, so build it from source until then:

```sh
dotnet publish src/MeowSharp -c Release -o ~/.local/share/meowsharp-app
dotnet ~/.local/share/meowsharp-app/meowsharp.dll install
```

`install` connects the MCP server and the skill to Claude Code, Codex,
and opencode, whichever it finds. Name an agent to connect only that
one. `uninstall` removes what it added, and `doctor` finds out why
something doesn't work. None of them touches what you changed yourself,
unless you add `--force`.

After `dotnet tool update`, restart your agents, and run
`meowsharp install` again to update the skill. On Windows, close the
agents and run `meowsharp stop` before the update, because it can't
replace a program that runs.

## Use

After edits with any tool, `meowsharp check` shows the errors and
warnings that are new since `meowsharp check --start`, and nothing when
there are none. A hook of a coding agent can run it after each edit. For
Claude Code, the command is `meowsharp check >&2 || exit 2`, which hands
the errors to the agent.

A script runs with your rights and isn't sandboxed. See the
[security policy](SECURITY.md).

## License

[Apache-2.0](LICENSE)
