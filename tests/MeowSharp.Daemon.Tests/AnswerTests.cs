// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Protocol;

namespace MeowSharp.Daemon.Tests;

/// <summary>What a script's reader sees: results and compile errors.</summary>
public sealed class AnswerTests
{
    private const string Code = "class Order\n{\n    public int Total;\n    void Submit() => Total = 1;\n}";

    [Theory]
    [InlineData("null", "null")]
    [InlineData("\"text\"", "text")]
    [InlineData("new[] { 1, 2 }", "1\n2")]
    [InlineData("new int[0]", "(empty)")]
    [InlineData("new[] { new[] { 1, 2 }, new int[0] }", "[1, 2]\n[]")]
    [InlineData("(1, \"a\", new[] { 2 })", "1 | a | [2]")]
    [InlineData("new Dictionary<string, int[]> { [\"a\"] = [1] }", "a: [1]")]
    [InlineData("new[] { 1, 2, 3 }.GroupBy(i => i % 2)", "1: [1, 3]\n0: [2]")]
    [InlineData("await FindAsync(\"Order.Total\")", "Order.Total at a.cs:3")]
    [InlineData("(await FindAsync(\"Order.Total\")).Locations", "a.cs:3")]
    [InlineData("Solution.Projects.First().Documents", "a.cs")]
    [InlineData("Solution.Projects", "App")]
    [InlineData("(await Solution.Projects.First().Documents.First().GetSyntaxRootAsync()).DescendantNodes().OfType<AssignmentExpressionSyntax>()", "a.cs:4: Total = 1")]
    [InlineData("(await ReferencesAsync()).To(await FindAsync(\"Order.Total\"))", "a.cs:4: M:Order.Submit writes F:Order.Total")]
    [InlineData("(await ReferencesAsync()).Declarations.Where(d => d.Name.Id == \"M:Order.Submit\")", "a.cs:4: M:Order.Submit")]
    public async Task A_result_shows_what_it_is_and_where(string code, string expected)
    {
        using var session = new TestSession(("a.cs", Code));

        Assert.Equal(expected, await session.PrintAsync(code));
    }

    [Theory]
    [InlineData("Solution.Project", "line 1: CS1061:", "  has: IEnumerable<Project> Solution.Projects")]
    [InlineData("\n  Math.Maxx(1, 2)", "line 2: CS0117:", "  has: byte Math.Max(byte val1, byte val2)")]
    [InlineData("Solution?.Project", "line 1: CS1061:", "  has: IEnumerable<Project> Solution.Projects")]
    [InlineData("Path.GetFileName(1)", "line 1: CS1503:", "  has: string? Path.GetFileName(string? path)")]
    [InlineData("new Uri()", "line 1: CS1729:", "  has: Uri.Uri(string uriString)")]
    public async Task A_compile_error_shows_what_there_is_instead(string code, string error, string suggestion)
    {
        using var session = new TestSession();

        var response = await session.RunAsync(code);

        Assert.Equal(RunOutcome.CompileError, response.Outcome);
        Assert.StartsWith(error, response.Text, StringComparison.Ordinal);
        Assert.Contains(suggestion, response.Text.Split('\n'));
    }

    [Fact]
    public async Task Of_many_errors_the_first_are_shown_and_the_others_counted()
    {
        using var session = new TestSession();

        var response = await session.RunAsync(string.Join('\n', Enumerable.Range(1, 10).Select(i => $"missing{i}();")));

        Assert.Equal(8, response.Text.Split('\n').Count(l => l.StartsWith("line ", StringComparison.Ordinal)));
        Assert.EndsWith("and 2 more error(s)\n", response.Text, StringComparison.Ordinal);
    }
}
