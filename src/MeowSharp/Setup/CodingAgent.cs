// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Nodes;

namespace MeowSharp.Setup;

/// <summary>A coding agent: where it keeps its MCP servers and skills for all projects of the user.</summary>
/// <param name="id">The name on the command line, which is also the name of its program.</param>
/// <param name="title">The name for people.</param>
internal abstract class CodingAgent(string id, string title)
{
    protected static readonly JsonDocumentOptions WithComments = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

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
            return JsonNode.Parse(text, null, WithComments)?["mcpServers"]?[ServerEntry.Name] is { } server
                ? new ServerEntry([$"{server["command"]}", .. ServerEntry.Strings(server["args"])], ServerEntry.IsSet(server["env"]))
                : null;
        }

        public override Task AddAsync(ServerEntry entry, CancellationToken cancellationToken) =>
            Programs.ExpectAsync(Program, ["mcp", "add", "--scope", "user", ServerEntry.Name, "--", .. entry.Command], cancellationToken);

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
                return error.Contains(ServerEntry.Name, StringComparison.Ordinal) ? null : throw new IOException($"`codex mcp get` failed: {error.Trim()}");
            }

            var server = JsonNode.Parse(output)?["transport"];
            return new ServerEntry(
                [$"{server?["command"]}", .. ServerEntry.Strings(server?["args"])],
                ServerEntry.IsSet(server?["env"]) || ServerEntry.IsSet(server?["env_vars"]) || ServerEntry.IsSet(server?["cwd"]));
        }

        public override Task AddAsync(ServerEntry entry, CancellationToken cancellationToken) =>
            Programs.ExpectAsync(Program, ["mcp", "add", ServerEntry.Name, "--", .. entry.Command], cancellationToken);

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
            (await FindAsync(cancellationToken).ConfigureAwait(false))?.Entry;

        public override Task AddAsync(ServerEntry entry, CancellationToken cancellationToken) =>
            Programs.ExpectAsync(Program, ["mcp", "add", "--global", ServerEntry.Name, "--", .. entry.Command], cancellationToken);

        // opencode has no command for this.
        public override async Task RemoveAsync(CancellationToken cancellationToken)
        {
            if (await FindAsync(cancellationToken).ConfigureAwait(false) is var (file, _))
            {
                var text = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                await File.WriteAllTextAsync(file, JsonText.Remove(text, Place), cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task<(string File, ServerEntry Entry)?> FindAsync(CancellationToken cancellationToken)
        {
            foreach (var file in Files.Select(f => Path.Combine(Settings, f)).Where(File.Exists))
            {
                var node = JsonNode.Parse(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false), null, WithComments);
                if (Place.Aggregate(node, (n, name) => (n as JsonObject)?[name]) is JsonObject server)
                {
                    return (file, new ServerEntry([.. ServerEntry.Strings(server["command"])], server.Any(p => p.Key is not "type" and not "command")));
                }
            }

            return null;
        }
    }
}
