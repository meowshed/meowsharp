// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon;
using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;

namespace MeowSharp.EndToEnd.Tests;

public sealed class SessionCloseTests
{
    [Fact]
    public async Task Only_a_session_that_nobody_uses_is_closed()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        using var log = new DaemonLog(Path.Combine(sandbox.Root, "daemon.log"));
        var clock = new Clock();
        using var solutions = new SolutionStore(log, clock);
        using var sessions = new SessionStore(solutions, null, clock);
        var release = Path.Combine(sandbox.Root, "release");
        await RunAsync("idle", "var n = 1;");
        await RunAsync("recent", "var n = 1;");
        var busy = RunAsync("busy", $"var n = 1; File.WriteAllText(@\"{release}.started\", \"\"); while (!File.Exists(@\"{release}\")) await Task.Delay(20);");
        while (!File.Exists($"{release}.started"))
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        clock.Pass(TimeSpan.FromMinutes(20));
        Assert.Equal(RunOutcome.Completed, await RunAsync("recent", "n"));
        clock.Pass(TimeSpan.FromMinutes(20));
        await File.WriteAllTextAsync(release, "", TestContext.Current.CancellationToken);

        Assert.Equal(RunOutcome.Completed, await busy);
        Assert.Equal(RunOutcome.Completed, await RunAsync("busy", "n"));
        Assert.Equal(RunOutcome.Completed, await RunAsync("recent", "n"));
        Assert.Equal(RunOutcome.CompileError, await RunAsync("idle", "n"));

        async Task<RunOutcome> RunAsync(string session, string code) => (await sessions.RunAsync(
            new RunRequest(Path.Combine(sandbox.Root, "App"), code, session, Reset: false, RunRequest.DefaultTimeoutSeconds),
            TestContext.Current.CancellationToken)).Outcome;
    }

    [Fact]
    public async Task A_solution_without_a_session_is_unloaded_and_comes_back()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        using var log = new DaemonLog(Path.Combine(sandbox.Root, "daemon.log"));
        var clock = new Clock();
        using var solutions = new SolutionStore(log, clock);
        using var sessions = new SessionStore(solutions, null, clock);
        var loaded = solutions.Get(Path.Combine(sandbox.Root, "App"));
        await RunAsync("var n = 1;");

        clock.Pass(TimeSpan.FromMinutes(20));
        Assert.Equal("1\n", await RunAsync("n"));
        clock.Pass(TimeSpan.FromMinutes(20));
        Assert.True(loaded.IsLoaded);
        clock.Pass(TimeSpan.FromMinutes(20));
        Assert.False(loaded.IsLoaded);

        Assert.Equal("True\n", await RunAsync("Solution.Projects.Single().Documents.Any(d => d.Name == \"First.cs\")"));
        Assert.True(loaded.IsLoaded);

        async Task<string> RunAsync(string code) => (await sessions.RunAsync(
            new RunRequest(Path.Combine(sandbox.Root, "App"), code, "s", Reset: false, RunRequest.DefaultTimeoutSeconds),
            TestContext.Current.CancellationToken)).Text.ReplaceLineEndings("\n");
    }

    /// <summary>A clock that moves only when told to, and then lets its timers fire.</summary>
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        private Action? _timers;

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _timers += () => callback(state);
            return new NoTimer();
        }

        public void Pass(TimeSpan time)
        {
            _now += time;
            _timers?.Invoke();
        }
    }

    private sealed class NoTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
