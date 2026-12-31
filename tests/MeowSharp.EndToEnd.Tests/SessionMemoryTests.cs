// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using MeowSharp.Daemon;
using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;
using Microsoft.CodeAnalysis;

namespace MeowSharp.EndToEnd.Tests;

public sealed class SessionMemoryTests
{
    private const int Sessions = 10;

    [Fact]
    public async Task Closed_sessions_are_freed()
    {
        using var workspace = new AdhocWorkspace();
        var snapshot = new SolutionSnapshot(workspace.CurrentSolution, Loads: 1, Version: 1, []);
        for (var i = 0; i < Sessions; i++)
        {
            await UseAsync(snapshot);
        }

        for (var i = 0; i < 20 && Alive() > 0; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, Alive());
    }

    private static int Alive() => AssemblyLoadContext.All.Count(c => c.Name == "session");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task UseAsync(SolutionSnapshot snapshot)
    {
        using var session = new Session(Path.GetTempPath());
        Assert.Equal(RunOutcome.Completed, await RunAsync("record Box(int Value); var box = new Box(1); Func<int> f = () => box.Value;"));
        Assert.Equal(RunOutcome.Completed, await RunAsync("await Task.Delay(1); Console.WriteLine(f()); new[] { box }.Select(b => b.Value)"));
        Assert.Equal(RunOutcome.Exception, await RunAsync("throw new InvalidOperationException();"));
        Assert.Equal(RunOutcome.TimedOut, await RunAsync("while (true) ;"));

        async Task<RunOutcome> RunAsync(string code) =>
            (await session.RunAsync(code, snapshot, TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken)).Outcome;
    }
}
