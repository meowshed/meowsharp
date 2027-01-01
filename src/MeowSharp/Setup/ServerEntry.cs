// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;

namespace MeowSharp.Setup;

/// <summary>How an agent starts an MCP server.</summary>
/// <param name="Command">The program and its arguments.</param>
/// <param name="HasMore">Whether the entry has settings that `install` doesn't write, such as variables.</param>
internal sealed record ServerEntry(IReadOnlyList<string> Command, bool HasMore = false)
{
    /// <summary>The name of the server in every agent.</summary>
    public const string Name = "meowsharp";

    /// <summary>The entry for this copy of MeowSharp.</summary>
    public static ServerEntry Own { get; } = new([Programs.Dotnet, Path.Combine(AppContext.BaseDirectory, "meowsharp.dll"), "mcp"]);

    /// <summary>Whether it starts some copy of MeowSharp in the way that `install` writes it.</summary>
    public bool IsInstalled => !HasMore && Command is [_, var program, "mcp"] && Path.GetFileName(program) == "meowsharp.dll";

    public bool IsSameAs(ServerEntry other) => Command.SequenceEqual(other.Command);

    public static IEnumerable<string> Strings(JsonNode? array) => (array as JsonArray ?? []).Select(n => $"{n}");

    /// <summary>Whether a setting has content.</summary>
    public static bool IsSet(JsonNode? node) => node is JsonObject { Count: > 0 } or JsonArray { Count: > 0 } or JsonValue;
}
