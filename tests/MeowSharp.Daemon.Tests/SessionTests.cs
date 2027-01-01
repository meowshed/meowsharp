// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Tests;

public sealed class SessionTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task A_client_that_leaves_loses_no_variables()
    {
        using var session = new TestSession();
        using var client = new CancellationTokenSource();
        await session.RunAsync("var kept = 42;");

        var left = session.TryRunAsync("await Task.Delay(-1, Cancellation);", cancellationToken: client.Token);
        await client.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);

        // A stuck session is replaced by a new one.
        Assert.False(session.Session.IsStuck);
        Assert.Equal("42", await session.PrintAsync("kept"));
    }

    [Fact]
    public async Task An_input_that_waits_reads_the_disk_when_its_turn_comes()
    {
        using var session = new TestSession();
        var gate = new TaskCompletionSource();
        AppDomain.CurrentDomain.SetData("gate", gate);

        var first = session.RunAsync("await ((TaskCompletionSource)AppDomain.CurrentDomain.GetData(\"gate\")).Task;");
        var second = session.RunAsync("1");
        Assert.Equal(1, session.Refreshes);
        gate.SetResult();
        await Task.WhenAll(first, second).WaitAsync(Limit, TestContext.Current.CancellationToken);

        Assert.Equal(2, session.Refreshes);
    }

    [Fact]
    public async Task An_input_that_waits_behind_a_stuck_one_does_not_run()
    {
        using var session = new TestSession();
        using var never = new ManualResetEventSlim();
        AppDomain.CurrentDomain.SetData("never", never);

        var stuck = session.RunAsync("((ManualResetEventSlim)AppDomain.CurrentDomain.GetData(\"never\")).Wait();", TimeSpan.FromMilliseconds(100));
        var waiting = session.TryRunAsync("1");

        Assert.Contains("The session is lost", (await stuck).Text, StringComparison.Ordinal);
        Assert.Null(await waiting);
        never.Set();
    }

    [Fact]
    public async Task An_idle_session_keeps_no_code_alive()
    {
        var (session, solution) = await UseAsync();
        for (var i = 0; i < 20 && solution.IsAlive; i++)
        {
            GC.Collect();
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.False(solution.IsAlive);
        session.Dispose();
    }

    [Fact]
    public async Task A_console_that_a_script_sets_does_not_last()
    {
        using var one = new TestSession();
        using var two = new TestSession();

        await two.RunAsync("Console.SetOut(new StringWriter());");

        Assert.Equal("out\nerror", await one.PrintAsync("Console.WriteLine(\"out\"); Console.Error.WriteLine(\"error\");"));
    }

    [Fact]
    public async Task Sessions_side_by_side_do_not_mix_up_their_types()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            using var session = new TestSession(("a.cs", "class A;"));
            await session.PrintAsync("var solution = Solution;");
            for (var i = 0; i < 5; i++)
            {
                Assert.Equal("A", await session.PrintAsync("(await FindAsync(\"A\", solution)).Name"));
            }
        })));
    }

    [Fact]
    public async Task Groups_and_dictionaries_print_their_keys()
    {
        using var session = new TestSession();

        Assert.Equal("a: [aa, ab]\nb: [b]", await session.PrintAsync("new[] { \"aa\", \"ab\", \"b\" }.GroupBy(s => s[0])"));
        Assert.Equal("x: [1, 2]", await session.PrintAsync("new Dictionary<string, List<int>> { [\"x\"] = [1, 2] }"));
    }

    [Theory]
    [InlineData("var b = a.Projects;", "b", "b")]
    [InlineData("var b = a.Projects; var c = b.First();", "c", "c")]
    [InlineData("var (b, c) = (a.Projects, 1);", "b", "b")]
    [InlineData("var b = Solution;", "b", null)]
    [InlineData("a = Solution; var b = a;", "b", null)]
    [InlineData("var a = Solution;", "a", null)]
    [InlineData("var b = new[] { 1 }.Select(a => a);", "b", null)]
    public async Task A_value_is_as_old_as_what_it_is_made_from(string input, string read, string? old)
    {
        using var session = new TestSession(("a.cs", "class A;"));
        await session.RunAsync("var a = Solution;");
        session.Version = 2;
        Assert.Equal(RunOutcome.Completed, (await session.RunAsync(input)).Outcome);

        var note = (await session.RunAsync($"{read}.ToString();")).Notes.SingleOrDefault();

        Assert.Equal(old is null, note is null);
        Assert.StartsWith(old is null ? "" : $"OLD CODE: the code has changed since {old} got", note ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Values_from_after_a_write_are_new()
    {
        using var session = new TestSession(("a.cs", "class A;"));
        await session.PrintAsync("var changed = await ReplaceAsync(\"A\", \"A\", \"B\");");

        // The write reads the disk again and gets the next version.
        session.OnRefresh = () => session.Version = session.Refreshes == 3 ? 2 : session.Version;
        await session.PrintAsync("var early = Solution; await ApplyAsync(changed); var late = Solution;");

        Assert.Empty((await session.RunAsync("late.ToString();")).Notes);
        Assert.Contains("early", Assert.Single((await session.RunAsync("early.ToString();")).Notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Members_left_out_are_named_even_when_the_graph_is_gone()
    {
        using var session = new TestSession(("a.cs", "interface I { void M(); } class A : I { public void M() { } } class B : I { public void M() { } }"));

        var response = await session.RunAsync("""
            async Task<int> Count() => (await CallsAsync(maxTargets: 1)).ReachedFrom(await NameAsync("I.M")).Count;
            var count = await Task.Run(Count);
            for (var i = 0; i < 3; i++) { await Task.Delay(1); GC.Collect(); GC.WaitForPendingFinalizers(); }
            count
            """);

        Assert.Equal("0\n", response.Text);
        Assert.StartsWith("LEFT OUT: ", Assert.Single(response.Notes), StringComparison.Ordinal);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(Session Session, WeakReference Solution)> UseAsync()
    {
        using var code = new TestCode(("a.cs", "class A;"));
        var session = new Session(code.Root, TimeProvider.System);
        var snapshot = new SolutionSnapshot(code.Solution, 1, 1, [], [], new HashSet<string>());
        var response = await session.RunAsync("Solution.ProjectIds.Count", _ => Task.FromResult(snapshot), Limit, TestContext.Current.CancellationToken);
        Assert.Equal(RunOutcome.Completed, response!.Outcome);
        return (session, new WeakReference(code.Solution));
    }
}
