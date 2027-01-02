// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon.Changes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Tests;

public sealed class DiagnosticsDiffTests
{
    [Theory]
    [InlineData("int a = X;", "int a = X;", "")]
    [InlineData("int a = X;", "// one\n// two\nint a = X;", "")]
    [InlineData("int a = X;", "int a = 1;", "-1")]
    [InlineData("int a = 1;", "int a = X;", "+1")]
    [InlineData("int a = X;", "int a = X;\nint b = X;", "+2")]
    [InlineData("int a = X;\nint b = X;", "int b = X;", "-1")]
    [InlineData("int a = X;", "int a = X + 1;", "")]
    [InlineData("int a = X;\nint b = 1;\nint c = 1;", "int a = 1;\nint b = 1;\nint c = X;", "+3 -1")]
    [InlineData("int a = X;\nint b = 1;", "int b = 1;\nint a = X;", "")]
    public void A_diagnostic_that_only_moved_is_neither_new_nor_gone(string before, string after, string expected)
    {
        var diff = new DiagnosticsDiff(
            Diagnose("a.cs", before), [.. Diagnose("a.cs", after)],
            new Dictionary<string, LineDiff> { ["a.cs"] = new LineDiff(SourceText.From(before), SourceText.From(after)) });

        Assert.Equal(expected, string.Join(' ', diff.New.Select(d => $"+{LineOf(d)}").Concat(diff.Gone.Select(d => $"-{LineOf(d)}"))));
    }

    [Fact]
    public void Code_that_moved_to_another_file_took_its_diagnostics_along()
    {
        var diff = new DiagnosticsDiff(Diagnose("a.cs", "int a = X;"), [.. Diagnose("b.cs", "// b\n  int a = X;")], new Dictionary<string, LineDiff>());

        Assert.Empty(diff.New);
        Assert.Empty(diff.Gone);
    }

    private static int LineOf(Diagnostic diagnostic) => diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1;

    private static IEnumerable<Diagnostic> Diagnose(string path, string text)
    {
        var tree = CSharpSyntaxTree.ParseText(text, path: path, cancellationToken: TestContext.Current.CancellationToken);
        return Enumerable.Range(0, text.Length).Where(i => text[i] == 'X').Select(i =>
            Diagnostic.Create("T1", "Test", "No X.", DiagnosticSeverity.Warning, DiagnosticSeverity.Warning, true, 1, location: Location.Create(tree, new TextSpan(i, 1))));
    }
}
