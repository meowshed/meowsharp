// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;

namespace MeowSharp.EndToEnd.Tests;

public sealed class LifecycleTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Clients_that_start_at_once_share_one_daemon()
    {
        await using var sandbox = new Sandbox();

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => sandbox.StatusAsync()));

        Assert.Single(answers.Select(Sandbox.DaemonOf).Distinct());
        Assert.All(answers, a => Assert.Contains("loaded 1 time(s)", a.Output, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_daemon_ends_when_nobody_uses_it_and_the_next_command_starts_another()
    {
        await using var sandbox = new Sandbox(idleSeconds: 1);
        var first = Sandbox.DaemonOf(await sandbox.StatusAsync());

        await WaitForEndAsync(first);

        Assert.NotEqual(first, Sandbox.DaemonOf(await sandbox.StatusAsync()));
    }

    [Fact]
    public async Task Stop_ends_the_daemon_and_starts_none()
    {
        await using var sandbox = new Sandbox();
        var daemon = Sandbox.DaemonOf(await sandbox.StatusAsync());

        Assert.Contains("stopping", (await sandbox.MeowSharpAsync("stop")).Output, StringComparison.Ordinal);
        await WaitForEndAsync(daemon);

        Assert.Contains("isn't running", (await sandbox.MeowSharpAsync("stop")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_path_without_a_solution_is_an_error_that_names_it()
    {
        await using var sandbox = new Sandbox();
        var missing = Path.Combine(sandbox.Root, "missing");

        var outcome = await sandbox.MeowSharpAsync("status", missing);

        Assert.Equal(1, outcome.ExitCode);
        Assert.Contains(missing, outcome.Error, StringComparison.Ordinal);
    }

    private static async Task WaitForEndAsync(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(Limit, TestContext.Current.CancellationToken);
        }
        catch (ArgumentException)
        {
            // It has already ended.
        }
    }
}
