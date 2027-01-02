// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MeowSharp.EndToEnd.Tests;

public sealed class McpTests
{
    [Fact]
    public async Task The_server_has_one_tool_that_remembers()
    {
        await using var sandbox = new Sandbox();
        await using var client = await sandbox.McpAsync();
        var tool = Assert.Single(await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("csharp", tool.Name);

        await CallAsync(client, "var n = 41;");
        var answer = await CallAsync(client, "n + 1");
        var failure = await CallAsync(client, "missing");

        Assert.StartsWith("42", Text(answer), StringComparison.Ordinal);
        Assert.True(failure.IsError);
        Assert.Contains("CS0103", Text(failure), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_after_the_daemon_ended_works_and_says_that_variables_are_gone()
    {
        await using var sandbox = new Sandbox();
        await using var client = await sandbox.McpAsync();
        await CallAsync(client, "var n = 1;");
        await sandbox.EndDaemonAsync();

        var answer = await CallAsync(client, "2");
        var next = await CallAsync(client, "3");

        Assert.NotEqual(true, answer.IsError);
        Assert.StartsWith("2", Text(answer), StringComparison.Ordinal);
        Assert.Contains("NEW SESSION", Text(answer), StringComparison.Ordinal);
        Assert.StartsWith("3", Text(next), StringComparison.Ordinal);
        Assert.DoesNotContain("NEW SESSION", Text(next), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_that_was_closed_is_reported_while_the_daemon_runs()
    {
        await using var sandbox = new Sandbox();
        await using var client = await sandbox.McpAsync();
        await CallAsync(client, "var n = 1;");
        await client.CallToolAsync(
            "csharp",
            new Dictionary<string, object?> { ["code"] = "await Task.Run(() => System.Threading.Thread.Sleep(20_000), CancellationToken.None); System.Threading.Thread.Sleep(20_000);", ["timeoutSeconds"] = 1 },
            cancellationToken: TestContext.Current.CancellationToken);

        var answer = await CallAsync(client, "2");
        var reset = await client.CallToolAsync(
            "csharp",
            new Dictionary<string, object?> { ["code"] = "3", ["reset"] = true },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("NEW SESSION", Text(answer), StringComparison.Ordinal);
        Assert.StartsWith("3", Text(reset), StringComparison.Ordinal);
        Assert.DoesNotContain("NEW SESSION", Text(reset), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_script_that_was_running_when_the_daemon_ended_is_not_run_again()
    {
        await using var sandbox = new Sandbox();
        await using var client = await sandbox.McpAsync();

        var answer = await CallAsync(
            client,
            """File.AppendAllText(Path.Combine(Root, "ran.txt"), "x"); System.Diagnostics.Process.GetCurrentProcess().Kill();""");
        var next = await CallAsync(client, "3");

        Assert.True(answer.IsError);
        Assert.Contains("may have run", Text(answer), StringComparison.Ordinal);
        Assert.Equal("x", sandbox.Read("App/ran.txt"));
        Assert.StartsWith("3", Text(next), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_input_that_does_not_compile_is_corrected_with_the_wrong_piece_only()
    {
        await using var sandbox = new Sandbox();
        await using var client = await sandbox.McpAsync();
        const string Ran = """File.AppendAllText(Path.Combine(Root, "ran.txt"), "x");""";

        Assert.Contains("CS0103", Text(await CallAsync(client, $"{Ran} var n = misssing; var m = alsoMissing; n + m")), StringComparison.Ordinal);
        Assert.Contains("is 0 times", Text(await CallAsync(client, "1", "other")), StringComparison.Ordinal);
        Assert.Contains("is 2 times", Text(await CallAsync(client, "1", "var ")), StringComparison.Ordinal);
        Assert.Contains("alsoMissing", Text(await CallAsync(client, "40", "misssing")), StringComparison.Ordinal);
        Assert.StartsWith("42", Text(await CallAsync(client, "2", "alsoMissing")), StringComparison.Ordinal);
        var again = await CallAsync(client, "3", "40");

        Assert.True(again.IsError);
        Assert.Contains("nothing to correct", Text(again), StringComparison.Ordinal);
        Assert.Equal("x", sandbox.Read("App/ran.txt"));
    }

    private static async Task<CallToolResult> CallAsync(McpClient client, string code, string? replace = null) =>
        await client.CallToolAsync(
            "csharp",
            new Dictionary<string, object?> { ["code"] = code, ["replace"] = replace },
            cancellationToken: TestContext.Current.CancellationToken);

    private static string Text(CallToolResult result) => ((TextContentBlock)result.Content[0]).Text;
}
