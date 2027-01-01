// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using MeowSharp.Daemon;
using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;
using Microsoft.CodeAnalysis;

namespace MeowSharp.EndToEnd.Tests;

public sealed class SessionMemoryTests
{
    // The scripts put weak references to their own types here. AssemblyLoadContext.All can't tell: it forgets a context
    // as soon as it is told to unload.
    private const string Slot = "meowsharp-session-types";
    private const int Sessions = 10;

    [Fact]
    public async Task Closed_sessions_are_freed()
    {
        var types = new List<WeakReference>();
        AppDomain.CurrentDomain.SetData(Slot, types);
        using var workspace = new AdhocWorkspace();
        var snapshot = new SolutionSnapshot(workspace.CurrentSolution, Loads: 1, Version: 1, [], [], new HashSet<string>());
        for (var i = 0; i < Sessions; i++)
        {
            await UseAsync(snapshot);
        }

        Assert.Equal(Sessions, types.Count);
        for (var i = 0; i < 20 && types.Any(t => t.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.DoesNotContain(types, t => t.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task UseAsync(SolutionSnapshot snapshot)
    {
        using var session = new Session(Path.GetTempPath(), TimeProvider.System, _ => Task.FromResult(snapshot.Solution));
        Assert.Equal(RunOutcome.Completed, await RunAsync($$"""
            record Box(int Value); var box = new Box(1); Func<int> f = () => box.Value;
            ((List<WeakReference>)AppDomain.CurrentDomain.GetData("{{Slot}}")).Add(new WeakReference(typeof(Box)));
            """));
        Assert.Equal(RunOutcome.Completed, await RunAsync("await Task.Delay(1); Console.WriteLine(f()); new[] { box }.Select(b => b.Value)"));
        Assert.Equal(RunOutcome.Exception, await RunAsync("throw new InvalidOperationException();"));
        Assert.Equal(RunOutcome.TimedOut, await RunAsync("while (true) ;"));

        async Task<RunOutcome> RunAsync(string code) =>
            (await session.RunAsync(code, snapshot, TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken)).Outcome;
    }
}
