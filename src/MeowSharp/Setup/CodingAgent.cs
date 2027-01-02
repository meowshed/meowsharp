// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json.Nodes;

namespace MeowSharp.Setup;

/// <summary>A coding agent: where it keeps its MCP servers and skills for all projects of the user.</summary>
/// <param name="id">The name on the command line, which is also the name of its program.</param>
/// <param name="title">The name for people.</param>
internal abstract class CodingAgent(string id, string title)
{
    public static IReadOnlyList<CodingAgent> All { get; } = [new ClaudeCode(), new Codex(), new OpenCode()];

    public string Id { get; } = id;

    public string Title { get; } = title;

    public bool IsFound => Programs.Find(Id) is not null;

    public abstract string SkillsDirectory { get; }

    protected static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    protected string Program => Programs.Find(Id) ?? throw new IOException($"{Title} isn't installed: there is no `{Id}` in PATH.");

    public abstract Task<ServerEntry?> ReadAsync(CancellationToken cancellationToken);

    public abstract Task AddAsync(ServerEntry entry, CancellationToken cancellationToken);

    public abstract Task RemoveAsync(CancellationToken cancellationToken);

    protected static string Directory(string variable, string standard) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } set ? set : Path.Combine(Home, standard);

    private sealed class ClaudeCode() : CodingAgent("claude", "Claude Code")
    {
        public override string SkillsDirectory => Path.Combine(Directory("CLAUDE_CONFIG_DIR", ".claude"), "skills");

        // `claude mcp get` would also start the server.
        private static string Settings => Path.Combine(Directory("CLAUDE_CONFIG_DIR", ""), ".claude.json");

        public override async Task<ServerEntry?> ReadAsync(CancellationToken cancellationToken)
        {
            if (!File.Exists(Settings))
            {
                return null;
            }

            var text = await File.ReadAllTextAsync(Settings, cancellationToken).ConfigureAwait(false);
            return JsonText.Get(text, "mcpServers", ServerEntry.Name) is { } server ? ServerEntry.Read(server) : null;
        }

        public override Task AddAsync(ServerEntry entry, CancellationToken cancellationToken) =>
            Programs.ExpectAsync(Program, ["mcp", "add", "--scope", "user", ServerEntry.Name, .. entry.ToArguments()], cancellationToken);

        public override Task RemoveAsync(CancellationToken cancellationToken) =>
            Programs.ExpectAsync(Program, ["mcp", "remove", "--scope", "user", ServerEntry.Name], cancellationToken);
    }

    private sealed class Codex() : CodingAgent("codex", "Codex")
    {
        public override string SkillsDirectory => Path.Combine(Home, ".agents", "skills");

        public override async Task<ServerEntry?> ReadAsync(CancellationToken cancellationToken)
        {
            var (exitCode, output, error) = await Programs.RunAsync(Program, ["mcp", "get", ServerEntry.Name, "--json"], cancellationToken)
                .ConfigureAwait(false);
            if (exitCode != 0)
            {
                return error.Contains($"No MCP server named '{ServerEntry.Name}'", StringComparison.Ordinal) ? null : throw new IOException($"`codex mcp get` failed: {error.Trim()}");
            }

            return JsonText.Get(output) is { } server ? ServerEntry.Read(server, server["transport"] as JsonObject) : null;
        }

        public override Task AddAsync(ServerEntry entry, CancellationToken cancellationToken) =>
            Programs.ExpectAsync(Program, ["mcp", "add", ServerEntry.Name, .. entry.ToArguments()], cancellationToken);

        public override Task RemoveAsync(CancellationToken cancellationToken) =>
            Programs.ExpectAsync(Program, ["mcp", "remove", ServerEntry.Name], cancellationToken);
    }

    private sealed class OpenCode() : CodingAgent("opencode", "opencode")
    {
        private static readonly string[] Files = ["opencode.jsonc", "opencode.json"];
        private static readonly string[] Place = ["mcp", "servers", ServerEntry.Name];

        public override string SkillsDirectory => Path.Combine(Settings, "skills");

        private static string Settings => Path.Combine(Directory("XDG_CONFIG_HOME", ".config"), "opencode");

        public override async Task<ServerEntry?> ReadAsync(CancellationToken cancellationToken) =>
            (await FindAsync(cancellationToken).ConfigureAwait(false)).Select(f => f.Entry).OrderBy(e => e.IsInstalled).FirstOrDefault();

        public override Task AddAsync(ServerEntry entry, CancellationToken cancellationToken) =>
            Programs.ExpectAsync(Program, ["mcp", "add", "--global", ServerEntry.Name, .. entry.ToArguments()], cancellationToken);

        // opencode has no command for this. It reads both files, so an entry in either one counts.
        public override async Task RemoveAsync(CancellationToken cancellationToken)
        {
            foreach (var (file, text, _) in await FindAsync(cancellationToken).ConfigureAwait(false))
            {
                await File.WriteAllBytesAsync(file, Encoding.UTF8.GetBytes(JsonText.Remove(text, Place)), cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<List<(string File, string Text, ServerEntry Entry)>> FindAsync(CancellationToken cancellationToken)
        {
            var found = new List<(string, string, ServerEntry)>();
            foreach (var file in Files.Select(f => Path.Combine(Settings, f)).Where(File.Exists))
            {
                // Unlike ReadAllText, this keeps a mark at the start.
                var text = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false));
                if (JsonText.Get(text, Place) is { } server)
                {
                    found.Add((file, text, ServerEntry.Read(server)));
                }
            }

            return found;
        }
    }
}
