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

    /// <summary>The entry for this copy of MeowSharp.</summary>
    public static ServerEntry Own { get; } = new([Programs.Dotnet, Path.Combine(AppContext.BaseDirectory, "meowsharp.dll"), "mcp"]);

    /// <summary>Whether the agent uses it.</summary>
    public bool IsEnabled { get; private init; } = true;

    /// <summary>Whether it has settings that `install` doesn't write, such as variables or time limits.</summary>
    public bool HasMore { get; private init; }

    /// <summary>The whole entry as the agent has it.</summary>
    public string Text { get; private init; } = string.Join(' ', Command);

    /// <summary>Whether it starts some copy of MeowSharp in the way that `install` writes it.</summary>
    public bool IsInstalled => IsEnabled && !HasMore && Command is [_, var program, "mcp"] && Path.GetFileName(program) == "meowsharp.dll";

    /// <summary>Reads an entry. Every setting that isn't known here counts as one of the user.</summary>
    /// <param name="server">What the agent has under the name.</param>
    /// <param name="program">The part with the program, when the agent keeps it apart.</param>
    public static ServerEntry Read(JsonObject server, JsonObject? program = null)
    {
        program ??= server;
        var settings = server.Concat(program).Where(p => IsSet(p.Value)).ToList();
        var isEnabled = !settings.Any(p => p.Key == "enabled" && p.Value is JsonValue value && value.TryGetValue(out bool isOn) && !isOn);
        return new ServerEntry([.. Strings(program["command"]), .. Strings(program["args"])])
        {
            IsEnabled = isEnabled,
            HasMore = settings.Any(p => p.Key is not ("name" or "type" or "transport" or "enabled" or "command" or "args")),
            Text = server.ToJsonString(),
        };
    }

    public bool IsSameAs(ServerEntry other) => Command.SequenceEqual(other.Command);

    private static IEnumerable<string> Strings(JsonNode? node) => node switch
    {
        JsonArray all => all.Select(n => $"{n}"),
        null => [],
        _ => [$"{node}"],
    };

    private static bool IsSet(JsonNode? node) => node is JsonObject { Count: > 0 } or JsonArray { Count: > 0 } or JsonValue;
}
