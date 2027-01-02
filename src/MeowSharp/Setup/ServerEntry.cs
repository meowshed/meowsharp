// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;

namespace MeowSharp.Setup;

/// <summary>How an agent starts an MCP server.</summary>
/// <param name="Command">The program and its arguments.</param>
internal sealed record ServerEntry(IReadOnlyList<string> Command)
{
    /// <summary>The name of the server in every agent.</summary>
    public const string Name = "meowsharp";

    private const string RootVariable = "DOTNET_ROOT";

    /// <summary>The entry for this copy of MeowSharp.</summary>
    public static ServerEntry Own { get; } = Of(AppContext.BaseDirectory, Programs.Dotnet);

    /// <summary>The variables that the program needs.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; private init; } = new Dictionary<string, string>();

    /// <summary>Whether the agent uses it.</summary>
    public bool IsEnabled { get; private init; } = true;

    /// <summary>Whether it has settings that `install` doesn't write, such as variables or time limits.</summary>
    public bool HasMore { get; private init; }

    /// <summary>The whole entry as the agent has it.</summary>
    public string Text { get; private init; } = string.Join(' ', Command);

    /// <summary>Whether it starts some copy of MeowSharp in the way that `install` writes it.</summary>
    public bool IsInstalled => IsEnabled && !HasMore && Command switch
    {
        [_, var program, "mcp"] => Environment.Count == 0 && Path.GetFileName(program) == "meowsharp.dll",
        [var tool, "mcp"] => Environment.Count == 1 && Path.IsPathRooted(tool) && Path.GetFileNameWithoutExtension(tool) == "meowsharp",
        _ => false,
    };

    /// <summary>The entry for a copy of MeowSharp.</summary>
    /// <param name="directory">The directory of the copy.</param>
    /// <param name="dotnet">The `dotnet` that runs it.</param>
    public static ServerEntry Of(string directory, string dotnet)
    {
        // An update of a .NET tool moves the copy and keeps the program beside the store. That one has to be told where
        // .NET is, because agents don't always have the variables of a shell.
        var store = directory.IndexOf(Path.Combine(" ", ".store", "meowsharp", " ").Trim(), StringComparison.OrdinalIgnoreCase);
        var tool = store < 0 ? null : Path.Combine(directory[..store], OperatingSystem.IsWindows() ? "meowsharp.exe" : "meowsharp");
        return File.Exists(tool)
            ? new ServerEntry([tool, "mcp"]) { Environment = new Dictionary<string, string> { [RootVariable] = Path.GetDirectoryName(dotnet)! } }
            : new ServerEntry([dotnet, Path.Combine(directory, "meowsharp.dll"), "mcp"]);
    }

    /// <summary>Reads an entry. Every setting that isn't known here counts as one of the user.</summary>
    /// <param name="server">What the agent has under the name.</param>
    /// <param name="program">The part with the program, when the agent keeps it apart.</param>
    public static ServerEntry Read(JsonObject server, JsonObject? program = null)
    {
        program ??= server;
        var settings = server.Concat(program).Where(p => IsSet(p.Value)).ToList();
        var isEnabled = !settings.Any(p => p.Key == "enabled" && p.Value is JsonValue value && value.TryGetValue(out bool isOn) && !isOn);
        var variables = (program["env"] ?? program["environment"]) as JsonObject;
        return new ServerEntry([.. Strings(program["command"]), .. Strings(program["args"])])
        {
            IsEnabled = isEnabled,
            Environment = variables?.ToDictionary(v => v.Key, v => $"{v.Value}") ?? [],
            HasMore = settings.Any(p => p.Key is not ("name" or "type" or "transport" or "enabled" or "command" or "args")
                && !(p.Value == variables && variables!.All(v => v.Key == RootVariable))),
            Text = server.ToJsonString(),
        };
    }

    public bool IsSameAs(ServerEntry other) =>
        Command.SequenceEqual(other.Command) && Environment.OrderBy(v => v.Key).SequenceEqual(other.Environment.OrderBy(v => v.Key));

    /// <summary>The end of the command line with which each agent adds a server.</summary>
    public IEnumerable<string> ToArguments() => [.. Environment.SelectMany(v => new[] { "--env", $"{v.Key}={v.Value}" }), "--", .. Command];

    private static IEnumerable<string> Strings(JsonNode? node) => node switch
    {
        JsonArray all => all.Select(n => $"{n}"),
        null => [],
        _ => [$"{node}"],
    };

    private static bool IsSet(JsonNode? node) => node is JsonObject { Count: > 0 } or JsonArray { Count: > 0 } or JsonValue;
}
