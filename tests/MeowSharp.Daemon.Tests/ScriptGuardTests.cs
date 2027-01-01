// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Tests;

public sealed class ScriptGuardTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    [Theory]
    [InlineData("Func<int, int> f = null; f = delegate (int n) { return f(n + 1) + 1; }; f(0)")]
    [InlineData("int z = 0; ref int F(int n) => ref F(n + 1); F(0)")]
    [InlineData("class A { A a = new A(); } new A()")]
    [InlineData("class A { public A Next { get; } = new(); } new A()")]
    [InlineData("class A { public A(object o) { } } class B() : A(new B()); new B()")]
    [InlineData("record A { A a = new(); } new A()")]
    [InlineData("partial class A { int x = 1; } partial class A { A a = new A(); } new A()")]
    [InlineData("class A { public event Action E { add => E += value; remove { } } } new A().E += () => { };")]
    [InlineData("class A { ~A() { } static A() { } public static A operator !(A a) => !a; } !new A()")]
    [InlineData("var all = new List<object>(); all.Add(all); all")]
    public async Task Endless_recursion_ends_as_an_exception(string code)
    {
        using var session = new TestSession();

        var response = await session.RunAsync(code);

        Assert.Equal(RunOutcome.Exception, response.Outcome);
        Assert.StartsWith("InsufficientExecutionStackException", response.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("int n = 1; switch (n) { case 1: goto case 1; }")]
    [InlineData("int n = 1; switch (n) { default: goto default; }")]
    [InlineData("do { } while (true);")]
    [InlineData("foreach (var (a, b) in Endless()) { } IEnumerable<(int, int)> Endless() { while (true) yield return (1, 2); }")]
    [InlineData("Task.WaitAll(Enumerable.Range(0, 2).Select(_ => Task.Delay(-1, Cancellation)).ToArray());")]
    [InlineData("Parallel.For(0, 2, _ => { while (true) ; });")]
    public async Task Code_that_never_ends_is_stopped(string code)
    {
        using var session = new TestSession();

        var response = await session.RunAsync(code, Short);

        Assert.Equal(RunOutcome.TimedOut, response.Outcome);
        Assert.StartsWith("Stopped after 0.3 seconds", response.Text, StringComparison.Ordinal);
        Assert.False(session.Session.IsStuck);
    }

    [Fact]
    public async Task What_an_input_leaves_behind_ends_when_its_time_is_up()
    {
        using var session = new TestSession();

        var task = await LeaveAsync(session, "left-by-time", Short);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task What_an_input_leaves_behind_ends_with_the_session()
    {
        using var session = new TestSession();
        var task = await LeaveAsync(session, "left-by-session", TimeSpan.FromMinutes(5));
        Assert.False(task.IsCompleted);

        session.Session.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Every_kind_of_body_still_does_what_it_says()
    {
        using var session = new TestSession();

        Assert.Equal("1 2 3 4 5 6 7 8 9 10 11 12", await session.PrintAsync("""
            class C(int n)
            {
                int _field = 1;
                public int Auto { get; set; } = 2;
                public int Arrow => _field + 2;
                public int Get { get => 4; }
                public int this[int i] => i;
                public C() : this(0) => Auto = 2;
                public static int operator +(C a, int b) => b;
                public static implicit operator int(C c) => 7;
                public int Method() => 8;
                public Func<int> Lambda { get; } = () => 9;
                public int Parameter => n;
            }

            int[] numbers = [11];
            ref int Ref() => ref numbers[0];
            int Throws() => throw new Exception();
            async Task Wait() => await Task.Yield();
            var c = new C();
            await Wait();
            Func<int> anonymous = delegate { return 12; };
            string.Join(" ", new C(1).Parameter, c.Auto, c.Arrow, c.Get, c[5], c + 6, (int)c, c.Method(), c.Lambda(), new C(10).Parameter, Ref(), anonymous())
            """));
    }

    [Fact]
    public async Task Expression_trees_stay_as_they_are()
    {
        using var session = new TestSession();

        Assert.Equal("1, 2", await session.PrintAsync("string.Join(\", \", from x in new[] { 1, 2, 3 }.AsQueryable() where new[] { 1, 2 }.Any(y => y == x) select x)"));
        Assert.Equal("(x + 1)", await session.PrintAsync("System.Linq.Expressions.LambdaExpression e = (int x) => x + 1; e.Body"));
        Assert.Equal("6", await session.PrintAsync("(from x in new[] { 1, 2, 3 } let y = new[] { x }.Select(z => z).First() select y).Sum()"));
    }

    [Fact]
    public async Task An_exception_has_the_line_of_the_source()
    {
        using var session = new TestSession();

        var response = await session.RunAsync("""
            int One() =>
                1;
            class C
            {
                public int P
                    => 2;
            }
            One();
            throw new Exception("x");
            """);

        Assert.StartsWith("Exception at line 9 of input 1: x", response.Text, StringComparison.Ordinal);
    }

    // The task comes back through the process, because the session gives out only text.
    private static async Task<Task> LeaveAsync(TestSession session, string slot, TimeSpan timeout)
    {
        var response = await session.RunAsync($"AppDomain.CurrentDomain.SetData(\"{slot}\", Task.Run(() => {{ while (true) ; }}));", timeout);
        Assert.Equal(RunOutcome.Completed, response.Outcome);
        return (Task)AppDomain.CurrentDomain.GetData(slot)!;
    }
}
