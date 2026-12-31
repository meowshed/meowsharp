// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class RunawayTests
{
    private static readonly string[] Endless =
    [
        "while (true) { try { } catch { } }",
        "again: goto again;",
        "Enumerable.Range(0, 2).Select(i => { for (;;) ; return i; })",
        "await Task.Delay(-1, Cancellation);",
    ];

    private static readonly string[] Recursive =
    [
        "int F(int n) => F(n + 1) + 1; F(0)",
        "class C { public int P { get { return P + 1; } } } new C().P",
        "class D { public int P => P + 1; } new D().P",
        "class E { public int P { get => P + 1; } } new E().P",
        "class G { public int this[int i] => this[i + 1] + 1; } new G()[0]",
        "class H { public H() => new H().ToString(); } new H()",
        "class I { public static I operator +(I a, I b) => a + b + a; } new I() + new I()",
        "class J { public static implicit operator int(J j) => 1 + (int)j; } (int)new J()",
        "Func<int, int> f = null; f = n => f(n + 1) + 1; f(0)",
    ];

    [Fact]
    public async Task Code_that_never_ends_is_stopped() =>
        await AllFailAsync(Endless, "Stopped after 1 seconds", "--timeout", "1");

    [Fact]
    public async Task Endless_recursion_does_not_end_the_daemon() =>
        await AllFailAsync(Recursive, "InsufficientExecutionStackException");

    /// <summary>Runs all cases at once in one daemon, which has to survive them.</summary>
    private static async Task AllFailAsync(string[] cases, string expected, params string[] options)
    {
        await using var sandbox = new Sandbox();
        var daemon = Sandbox.DaemonOf(await sandbox.StatusAsync());

        var outcomes = await Task.WhenAll(cases.Select((code, i) => sandbox.RunCodeAsync(code, ["--session", $"{i}", .. options])));

        Assert.All(cases.Zip(outcomes), c =>
        {
            Assert.True(c.Second.ExitCode == 1, $"{c.First}: {c.Second}");
            Assert.Contains(expected, c.Second.Error, StringComparison.Ordinal);
        });
        Assert.Equal(daemon, Sandbox.DaemonOf(await sandbox.StatusAsync()));
    }
}
