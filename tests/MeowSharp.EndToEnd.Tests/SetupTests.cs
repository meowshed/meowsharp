// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MeowSharp.EndToEnd.Tests;

/// <summary>Sets up agents in a home directory of its own. Small scripts stand in for the agents.</summary>
[UnsupportedOSPlatform("windows")]
public sealed class SetupTests : IAsyncDisposable
{
    private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "meowsharp.dll");

    private static readonly string[] Cleared = ["CLAUDE_CONFIG_DIR", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "DOTNET_ROOT"];

    private readonly Sandbox _sandbox = new();

    public SetupTests()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The agents of these tests are shell scripts.");

        // Each does to its settings what the real agent does. None of the arguments needs quoting in JSON.
        AddAgent("claude", """
            case "$2" in
              add) shift 6; c=$1; shift; printf '{"mcpServers":{"meowsharp":{"command":"%s","args":["%s","%s"],"env":{}}}}' "$c" "$1" "$2" > "$HOME/.claude.json" ;;
              remove) echo '{"mcpServers":{}}' > "$HOME/.claude.json" ;;
            esac
            """);
        AddAgent("opencode", """
            shift 5
            printf '{\n  // mine\n  "theme": "x",\n  "mcp": {\n    "servers": {\n      "other": { "type": "local" }, // stays\n      "meowsharp": {\n        "type": "local",\n        "command": ["%s", "%s", "%s"]\n      }\n    }\n  }\n}\n' "$1" "$2" "$3" > "$HOME/.config/opencode/opencode.jsonc"
            """);
        _sandbox.Write("home/.config/opencode/opencode.jsonc", "{}");
    }

    private string Home => Path.Combine(_sandbox.Root, "home");

    public ValueTask DisposeAsync() => _sandbox.DisposeAsync();

    [Fact]
    public async Task An_installed_server_answers_without_the_environment_of_a_shell()
    {
        await _sandbox.ExpectAsync("dotnet", "restore", "App");
        Assert.Equal(0, (await RunAsync("install", "claude")).ExitCode);
        var server = JsonNode.Parse(_sandbox.Read("home/.claude.json"))!["mcpServers"]!["meowsharp"]!;

        await using var client = await McpClient.CreateAsync(
            new StdioClientTransport(new StdioClientTransportOptions
            {
                Command = $"{server["command"]}",
                Arguments = [.. server["args"]!.AsArray().Select(a => $"{a}")],
                WorkingDirectory = Path.Combine(_sandbox.Root, "App"),
                EnvironmentVariables = new Dictionary<string, string?>
                {
                    ["PATH"] = "/usr/bin:/bin",
                    ["DOTNET_ROOT"] = null,
                    ["DOTNET_HOST_PATH"] = null,
                    ["MEOWSHARP_CHANNEL"] = _sandbox.Channel,
                    ["MEOWSHARP_CACHE"] = "off",
                },
            }),
            cancellationToken: TestContext.Current.CancellationToken);
        var answer = await client.CallToolAsync(
            "csharp",
            new Dictionary<string, object?> { ["code"] = "(await FindAsync(\"First\")).Name" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("First", answer.Content.OfType<TextContentBlock>().First().Text.Trim());
    }

    [Fact]
    public async Task Uninstall_removes_what_install_added_and_nothing_else()
    {
        _sandbox.Write("home/.claude/skills/mine/SKILL.md", "mine");

        Assert.Equal(0, (await RunAsync("install")).ExitCode);
        Assert.Contains("already there", (await RunAsync("install")).Output, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(Home, ".claude/skills/meowsharp/references/search.md")));
        Assert.Equal(0, (await RunAsync("doctor")).ExitCode);
        Assert.Equal(0, (await RunAsync("uninstall")).ExitCode);

        Assert.Equal(
            "{\n  // mine\n  \"theme\": \"x\",\n  \"mcp\": {\n    \"servers\": {\n      \"other\": { \"type\": \"local\" }, // stays\n    }\n  }\n}\n",
            _sandbox.Read("home/.config/opencode/opencode.jsonc"));
        Assert.DoesNotContain("meowsharp", _sandbox.Read("home/.claude.json"), StringComparison.Ordinal);
        Assert.Equal("mine", _sandbox.Read("home/.claude/skills/mine/SKILL.md"));
        Assert.False(Directory.Exists(Path.Combine(Home, ".claude/skills/meowsharp")));
        Assert.False(Directory.Exists(Path.Combine(Home, ".config/opencode/skills/meowsharp")));
    }

    [Fact]
    public async Task What_the_user_changed_is_kept_until_forced()
    {
        const string Skill = "home/.claude/skills/meowsharp/SKILL.md";
        const string Server = """{"mcpServers":{"meowsharp":{"command":"my-wrapper","args":["mcp"]}}}""";
        await RunAsync("install", "claude");
        var original = _sandbox.Read(Skill);
        _sandbox.Write(Skill, "changed");
        _sandbox.Write("home/.claude.json", Server);

        foreach (var command in new[] { "install", "uninstall" })
        {
            var outcome = await RunAsync(command, "claude");

            Assert.Equal(1, outcome.ExitCode);
            Assert.Contains("server kept", outcome.Output, StringComparison.Ordinal);
            Assert.Contains("skill kept", outcome.Output, StringComparison.Ordinal);
            Assert.Equal("changed", _sandbox.Read(Skill));
            Assert.Equal(Server, _sandbox.Read("home/.claude.json"));
        }

        Assert.Equal(0, (await RunAsync("install", "claude", "--force")).ExitCode);
        Assert.Equal(original, _sandbox.Read(Skill));
        Assert.Contains(Program, _sandbox.Read("home/.claude.json"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_lost_halfway_is_shown()
    {
        _sandbox.Write("home/.claude.json", """{"mcpServers":{"meowsharp":{"command":"my-wrapper","timeout":5}}}""");
        AddAgent("claude", """
            case "$2" in
              add) echo "no space" >&2; exit 1 ;;
              remove) echo '{"mcpServers":{}}' > "$HOME/.claude.json" ;;
            esac
            """);

        var outcome = await RunAsync("install", "claude", "--force");

        Assert.Equal(1, outcome.ExitCode);
        Assert.Contains("no space", outcome.Output, StringComparison.Ordinal);
        Assert.Contains("""{"command":"my-wrapper","timeout":5}""", outcome.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_in_both_files_of_opencode_is_removed_from_both()
    {
        await RunAsync("install", "opencode");
        _sandbox.Write("home/.config/opencode/opencode.json", _sandbox.Read("home/.config/opencode/opencode.jsonc"));

        Assert.Equal(0, (await RunAsync("uninstall", "opencode")).ExitCode);

        Assert.DoesNotContain("meowsharp", _sandbox.Read("home/.config/opencode/opencode.jsonc"), StringComparison.Ordinal);
        Assert.DoesNotContain("meowsharp", _sandbox.Read("home/.config/opencode/opencode.json"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_names_a_disabled_server_and_settings_it_cannot_read()
    {
        await RunAsync("install", "opencode");
        const string Settings = "home/.config/opencode/opencode.jsonc";
        _sandbox.Write(Settings, _sandbox.Read(Settings).Replace("\"command\":", "\"enabled\": false, \"command\":", StringComparison.Ordinal));
        _sandbox.Write("home/.claude.json", """{"mcpServers":{},"mcpServers":{}}""");

        var found = await RunAsync("doctor");

        Assert.Equal(1, found.ExitCode);
        Assert.Contains("the server is disabled", found.Output, StringComparison.Ordinal);
        Assert.Contains("aren't valid JSON", found.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Doctor_names_an_old_skill_and_a_server_that_does_not_start()
    {
        await RunAsync("install", "claude");

        // As another build would have left it: the hash fits the text.
        _sandbox.Write("home/.claude/skills/meowsharp/SKILL.md", "old");
        var hashes = JsonNode.Parse(_sandbox.Read("home/.claude/skills/meowsharp/.installed.json"))!;
        hashes["SKILL.md"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("old"u8));
        _sandbox.Write("home/.claude/skills/meowsharp/.installed.json", hashes.ToJsonString());
        _sandbox.Write("home/.claude.json", _sandbox.Read("home/.claude.json").Replace(Program, "/gone/meowsharp.dll", StringComparison.Ordinal));

        var found = await RunAsync("doctor", "claude");

        Assert.Equal(1, found.ExitCode);
        Assert.Contains("the skill is that of another build", found.Output, StringComparison.Ordinal);
        Assert.Contains("the server doesn't start", found.Output, StringComparison.Ordinal);
        Assert.Contains("/gone/meowsharp.dll", found.Output, StringComparison.Ordinal);
        Assert.Equal(0, (await RunAsync("install", "claude")).ExitCode);
        Assert.Equal(0, (await RunAsync("doctor", "claude")).ExitCode);
    }

    [Fact]
    public async Task Doctor_names_a_missing_sdk()
    {
        // A .NET with the runtime alone.
        var real = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "..", "..", ".."));
        var copy = Directory.CreateDirectory(Path.Combine(_sandbox.Root, "dotnet")).FullName;
        File.Copy(Path.Combine(real, "dotnet"), Path.Combine(copy, "dotnet"));
        foreach (var part in new[] { "host", "shared" })
        {
            await _sandbox.ExpectAsync("cp", "-R", Path.Combine(real, part), copy);
        }

        var found = await RunAsync(Path.Combine(copy, "dotnet"), ["doctor", "claude"]);

        Assert.Equal(1, found.ExitCode);
        Assert.Contains("has no SDK", found.Output, StringComparison.Ordinal);
    }

    private void AddAgent(string name, string script)
    {
        _sandbox.Write($"bin/{name}", $"#!/bin/sh\nset -e\n{script}\n");
        File.SetUnixFileMode(Path.Combine(_sandbox.Root, "bin", name), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private Task<Outcome> RunAsync(params string[] arguments) => RunAsync("dotnet", arguments);

    private Task<Outcome> RunAsync(string dotnet, string[] arguments) => _sandbox.RunAsync(dotnet, [Program, .. arguments], "", start =>
    {
        start.Environment["HOME"] = Home;
        start.Environment["PATH"] = $"{Path.Combine(_sandbox.Root, "bin")}:/usr/bin:/bin";
        foreach (var variable in Cleared)
        {
            start.Environment.Remove(variable);
        }
    });
}
