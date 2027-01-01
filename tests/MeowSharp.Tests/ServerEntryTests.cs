// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;
using MeowSharp.Setup;

namespace MeowSharp.Tests;

public sealed class ServerEntryTests
{
    /// <summary>What Codex prints for a server that `install` added.</summary>
    private const string Codex = """
        {"name":"meowsharp","enabled":true,"disabled_reason":null,
         "transport":{"type":"stdio","command":"dotnet","args":["/m/meowsharp.dll","mcp"],"env":null,"env_vars":[],"cwd":null},
         "enabled_tools":null,"disabled_tools":null,"startup_timeout_sec":null,"tool_timeout_sec":null}
        """;

    [Theory]
    [InlineData("""{"command":"dotnet","args":["/m/meowsharp.dll","mcp"],"env":{}}""", true)]
    [InlineData("""{"type":"local","command":["dotnet","/m/meowsharp.dll","mcp"]}""", true)]
    [InlineData("""{"type":"local","command":["dotnet","/m/meowsharp.dll","mcp"],"enabled":true}""", true)]
    [InlineData("""{"type":"local","command":["dotnet","/m/meowsharp.dll","mcp"],"enabled":false}""", false)]
    [InlineData("""{"command":"dotnet","args":["/m/meowsharp.dll","mcp"],"env":{"A":"1"}}""", false)]
    [InlineData("""{"command":"dotnet","args":["/m/meowsharp.dll","mcp"],"timeout":5}""", false)]
    [InlineData("""{"command":"my-wrapper","args":["mcp"]}""", false)]
    [InlineData("""{"type":"http","url":"http://localhost"}""", false)]
    [InlineData("""{"command":{"a":1},"args":"mcp"}""", false)]
    public void Only_what_install_writes_may_be_replaced(string json, bool isInstalled) =>
        Assert.Equal(isInstalled, ServerEntry.Read(Parse(json)).IsInstalled);

    [Theory]
    [InlineData("", "", true)]
    [InlineData("\"startup_timeout_sec\":null", "\"startup_timeout_sec\":30", false)]
    [InlineData("\"cwd\":null", "\"cwd\":\"/code\"", false)]
    [InlineData("\"enabled\":true", "\"enabled\":false", false)]
    public void A_setting_outside_the_program_counts_too(string old, string @new, bool isInstalled)
    {
        var server = Parse(old.Length == 0 ? Codex : Codex.Replace(old, @new, StringComparison.Ordinal));

        Assert.Equal(isInstalled, ServerEntry.Read(server, (JsonObject)server["transport"]!).IsInstalled);
    }

    private static JsonObject Parse(string json) => JsonText.Get(json)!;
}
