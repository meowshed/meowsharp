// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Text.Json;
using MeowSharp.Daemon.Caching;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Tests;

public sealed class SavedDiagnosticTests
{
    [Theory]
    [InlineData("class A { int f = \"\"; }")]
    [InlineData("class A { void M() { int unused; } }")]
    [InlineData("class A {\n#line 7 \"form.txt\"\nint f = \"\"; }")]
    public async Task A_diagnostic_in_the_code_comes_back_as_it_was(string text)
    {
        using var code = new TestCode(("a.cs", text));
        var project = code.Solution.Projects.Single();
        var all = (await project.GetCompilationAsync(TestContext.Current.CancellationToken))!.GetDiagnostics(TestContext.Current.CancellationToken);

        var back = await ReopenAsync(all, project);

        Assert.NotEmpty(all);
        Assert.Equal(all.Select(Details), back.Select(Details));
        Assert.Same(all[0].Location.SourceTree, back[0].Location.SourceTree);
    }

    [Fact]
    public async Task One_outside_of_the_code_keeps_all_that_it_says()
    {
        using var code = new TestCode();
        var place = Location.Create("words.txt", new TextSpan(3, 2), new LinePositionSpan(new LinePosition(1, 0), new LinePosition(1, 2)));
        var descriptor = new DiagnosticDescriptor(
            "X1", "Title", "Say {0}", "Words", DiagnosticSeverity.Info, true, "Why", "https://example.invalid", WellKnownDiagnosticTags.Unnecessary);
        var made = Diagnostic.Create(descriptor, place, [place], new Dictionary<string, string?> { ["a"] = "1" }.ToImmutableDictionary(), "it");
        var bare = Diagnostic.Create(descriptor, Location.None, "nothing");

        var back = await ReopenAsync([made, bare], code.Solution.Projects.Single());

        Assert.Equal(new[] { made, bare }.Select(Details), back.Select(Details));
        Assert.Equal([WellKnownDiagnosticTags.Unnecessary], back[0].Descriptor.CustomTags);
        Assert.Equal("1", back[0].Properties["a"]);
    }

    private static async Task<ImmutableArray<Diagnostic>> ReopenAsync(IEnumerable<Diagnostic> diagnostics, Project project)
    {
        var stored = JsonSerializer.Serialize(diagnostics.Select(SavedDiagnostic.Of));
        return await SavedDiagnostic.OpenAsync(
            JsonSerializer.Deserialize<List<SavedDiagnostic>>(stored)!, project, TestContext.Current.CancellationToken);
    }

    private static string Details(Diagnostic d) =>
        $"{d} {d.Severity} {d.DefaultSeverity} {d.WarningLevel} {d.Descriptor.Category} {d.Descriptor.Title} {d.Descriptor.Description} "
        + $"{d.Descriptor.HelpLinkUri} {d.Location.SourceSpan} {d.Location.GetMappedLineSpan()} {string.Join(',', d.AdditionalLocations)}";
}
