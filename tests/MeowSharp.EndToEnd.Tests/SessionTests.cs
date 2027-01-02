// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class SessionTests
{
    [Fact]
    public async Task An_input_uses_what_earlier_ones_declared_until_a_reset()
    {
        await using var sandbox = new Sandbox();
        await PrintsAsync(sandbox, "var n = 20; int Twice(int x) => 2 * x; record Box(int Value);", "(done, no value)\n");

        await PrintsAsync(sandbox, "new Box(Twice(n) + 2)", "Box { Value = 42 }\n");

        await FailsAsync(sandbox, "n", "CS0103", "--reset");
    }

    [Fact]
    public async Task Only_an_expression_at_the_end_has_a_value()
    {
        await using var sandbox = new Sandbox();

        await PrintsAsync(sandbox, "string s = null; s", "null\n");
        await PrintsAsync(sandbox, "Console.WriteLine(\"a\"); (string)null", "a\nnull\n");
        await PrintsAsync(sandbox, "s?.Trim();", "(done, no value)\n");
        await PrintsAsync(sandbox, "await Task.Delay(1)", "(done, no value)\n");
        await PrintsAsync(sandbox, "Console.WriteLine(\"a\")", "a\n");
    }

    [Fact]
    public async Task Await_with_a_parenthesis_waits_also_inside_a_block()
    {
        await using var sandbox = new Sandbox();

        await PrintsAsync(
            sandbox,
            """
            var names = new List<string>();
            foreach (var text in new[] { "one" })
            {
                names.Add(await (Task.FromResult(text)));
                names.Add((await (Task.FromResult(new { Text = await (Task.FromResult(text)) }))).Text.ToUpper());
                var length = await (Task.FromResult(text)).ContinueWith(t => t.Result.Length) + 1;
                names.Add($"{length}");
                await (Task.CompletedTask);
            }

            string.Join(" ", names)
            """,
            "one ONE 4\n");
        await FailsAsync(sandbox, "if (true)\n{\n    await (Task.CompletedTask);\n    Missing();\n}", "line 4: CS0103");
    }

    [Fact]
    public async Task Results_name_the_place()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");

        await PrintsAsync(
            sandbox,
            "await SymbolFinder.FindSourceDeclarationsAsync(Solution, \"First\", false)",
            "First at First.cs:1\n");
    }

    [Fact]
    public async Task A_compile_error_shows_what_would_fit()
    {
        await using var sandbox = new Sandbox();

        await FailsAsync(sandbox, "var a = 1;\nSolution.Project", "line 2: CS1061");
        await FailsAsync(sandbox, "Solution.Project", "has: IEnumerable<Project> Solution.Projects");
        await FailsAsync(sandbox, "await SymbolFinder.FindCallersAsync(Solution)", "FindCallersAsync(ISymbol symbol, Solution solution");
    }

    [Fact]
    public async Task An_exception_names_its_line_and_keeps_the_session()
    {
        await using var sandbox = new Sandbox();
        await PrintsAsync(sandbox, "int[] none = [];", "(done, no value)\n");

        await FailsAsync(sandbox, "var i = 3;\n\nnone[i]", "IndexOutOfRangeException at line 3");

        await PrintsAsync(sandbox, "none.Length", "0\n");
    }

    [Fact]
    public async Task Only_values_that_can_be_from_old_code_are_announced()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        await sandbox.RunCodeAsync("var a = Solution; var b = Solution; var c = Solution; var d = Solution;");
        sandbox.Write("App/First.cs", "class Renamed;");

        // `a` is set before it is read, and the others only share their name.
        Assert.Empty((await sandbox.RunCodeAsync("a = Solution; var b = a; new[] { 1 }.Select(c => c + 1).Count()")).Error);
        Assert.Empty((await sandbox.RunCodeAsync("a.Id")).Error);

        Assert.StartsWith("OLD CODE: the code has changed since c got", (await sandbox.RunCodeAsync("if (c is null) c = Solution; var e = 1;")).Error, StringComparison.Ordinal);
        Assert.StartsWith("OLD CODE: the code has changed since c got", (await sandbox.RunCodeAsync("c = c.WithProjectFilePath(c.ProjectIds[0], null);")).Error, StringComparison.Ordinal);
        Assert.StartsWith("OLD CODE: the code has changed since d got", (await sandbox.RunCodeAsync("Console.WriteLine(d.Id); d = Solution;")).Error, StringComparison.Ordinal);
        Assert.StartsWith("OLD CODE: the code has changed since c got", (await sandbox.RunCodeAsync("c.Id")).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cut_output_and_values_from_old_code_are_announced()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        var cut = await sandbox.RunCodeAsync("var before = Solution; new string('x', 40000)");
        Assert.Contains("30000 of 40001 characters", cut.Error, StringComparison.Ordinal);

        sandbox.Write("App/First.cs", "class Renamed;");

        Assert.Contains("OLD CODE", (await sandbox.RunCodeAsync("before.Id")).Error, StringComparison.Ordinal);
        Assert.Empty((await sandbox.RunCodeAsync("var limit = 3; Solution.Id")).Error);
        sandbox.Write("App/First.cs", "class Again;");
        Assert.Empty((await sandbox.RunCodeAsync("limit")).Error);
    }

    [Fact]
    public async Task Sessions_do_not_share_names_or_output()
    {
        await using var sandbox = new Sandbox();
        await PrintsAsync(sandbox, "var mine = 1;", "(done, no value)\n");
        await FailsAsync(sandbox, "mine", "CS0103", "--session", "other");

        var both = await Task.WhenAll(
            sandbox.RunCodeAsync("for (var i = 0; i < 20; i++) { Console.WriteLine('a'); await Task.Delay(5); }", "--session", "a"),
            sandbox.RunCodeAsync("for (var i = 0; i < 20; i++) { Console.WriteLine('b'); await Task.Delay(5); }", "--session", "b"));

        Assert.DoesNotContain("b", both[0].Output, StringComparison.Ordinal);
        Assert.DoesNotContain("a", both[1].Output, StringComparison.Ordinal);
    }

    private static async Task PrintsAsync(Sandbox sandbox, string code, string expected)
    {
        var outcome = await sandbox.RunCodeAsync(code);
        Assert.True(outcome.ExitCode == 0, outcome.ToString());
        Assert.Equal(expected, outcome.Output.ReplaceLineEndings("\n"));
    }

    private static async Task FailsAsync(Sandbox sandbox, string code, string expected, params string[] options)
    {
        var outcome = await sandbox.RunCodeAsync(code, options);
        Assert.Equal(1, outcome.ExitCode);
        Assert.Contains(expected, outcome.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_session_nothing_is_remembered()
    {
        await using var sandbox = new Sandbox();
        string[] run = [Path.Combine(AppContext.BaseDirectory, "meowsharp.dll"), "run", "--path", Path.Combine(sandbox.Root, "App")];

        var first = await sandbox.RunAsync("dotnet", run, "var n = 1; n");
        var second = await sandbox.RunAsync("dotnet", run, "n");

        Assert.Equal("1", first.Output.Trim());
        Assert.Contains("CS0103", second.Error, StringComparison.Ordinal);
    }
}
