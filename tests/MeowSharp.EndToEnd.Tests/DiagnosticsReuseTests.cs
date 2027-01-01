// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Collections.Immutable;
using MeowSharp.Daemon;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.EndToEnd.Tests;

public sealed class DiagnosticsReuseTests
{
    [Fact]
    public async Task Only_a_changed_project_and_what_depends_on_it_are_checked_again()
    {
        using var workspace = new AdhocWorkspace();
        var rule = new CountingRule();
        var solution = Create(workspace, rule);
        await CheckAsync(solution);
        Assert.Equal(["Alone", "Base", "User"], rule.TakeChecked());

        await CheckAsync(solution);
        Assert.Empty(rule.TakeChecked());

        var document = solution.Projects.Single(p => p.Name == "Base").Documents.Single();
        await CheckAsync(solution.WithDocumentText(document.Id, SourceText.From("public class Changed;")));
        Assert.Equal(["Base", "User"], rule.TakeChecked());

        await CheckAsync(solution);
        Assert.Empty(rule.TakeChecked());
    }

    [Fact]
    public async Task Changed_settings_files_and_rules_are_noticed()
    {
        using var workspace = new AdhocWorkspace();
        var rule = new CountingRule();
        var solution = Create(workspace, rule);
        await CheckAsync(solution);
        rule.TakeChecked();
        var id = solution.Projects.Single(p => p.Name == "Alone").Id;

        var added = solution.AddAdditionalDocument(DocumentId.CreateNewId(id), "list.txt", "one");
        await CheckAsync(added);
        Assert.Equal(["Alone"], rule.TakeChecked());

        var list = added.GetProject(id)!.AdditionalDocuments.Single().Id;
        await CheckAsync(added.WithAdditionalDocumentText(list, SourceText.From("two")));
        Assert.Equal(["Alone"], rule.TakeChecked());

        var configured = solution.AddAnalyzerConfigDocument(
            DocumentId.CreateNewId(id),
            ".editorconfig",
            SourceText.From("root = true\n[*.cs]\ndotnet_diagnostic.TEST1.severity = error\n"),
            filePath: "/code/.editorconfig");
        var found = Assert.Single(await CheckAsync(configured), d => d.GetMessage(null).EndsWith("Alone", StringComparison.Ordinal));
        Assert.Equal(DiagnosticSeverity.Error, found.Severity);
        rule.TakeChecked();

        var other = new CountingRule();
        await CheckAsync(solution.WithProjectAnalyzerReferences(id, [new AnalyzerImageReference([other])]));
        Assert.Equal(["Alone"], other.TakeChecked());
        Assert.Empty(rule.TakeChecked());
    }

    private static Task<ImmutableArray<Diagnostic>> CheckAsync(Solution solution) =>
        BuildDiagnostics.GetAsync(solution.Projects, DiagnosticSeverity.Warning, TestContext.Current.CancellationToken);

    private static Solution Create(AdhocWorkspace workspace, CountingRule rule)
    {
        var solution = workspace.CurrentSolution;
        foreach (var name in new[] { "Alone", "Base", "User" })
        {
            var id = ProjectId.CreateNewId();
            solution = solution
                .AddProject(ProjectInfo.Create(
                    id,
                    VersionStamp.Default,
                    name,
                    name,
                    LanguageNames.CSharp,
                    compilationOptions: new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
                    metadataReferences: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                    analyzerReferences: [new AnalyzerImageReference([rule])]))
                .AddDocument(DocumentId.CreateNewId(id), $"{name}.cs", $"public class {name};", filePath: $"/code/{name}.cs");
        }

        var (@base, user) = (solution.Projects.Single(p => p.Name == "Base"), solution.Projects.Single(p => p.Name == "User"));
        return solution.AddProjectReference(user.Id, new ProjectReference(@base.Id));
    }

#pragma warning disable RS1001, RS1036, RS2008 // It isn't packaged as an analyzer.
    private sealed class CountingRule : DiagnosticAnalyzer
    {
        private static readonly DiagnosticDescriptor Rule = new("TEST1", "Seen", "Saw {0}", "Test", DiagnosticSeverity.Warning, true);
        private readonly ConcurrentQueue<string> _checked = [];

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

        /// <summary>The projects checked since the last call.</summary>
        public string[] TakeChecked()
        {
            string[] names = [.. _checked.Order(StringComparer.Ordinal)];
            _checked.Clear();
            return names;
        }

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.RegisterSymbolAction(
                c =>
                {
                    _checked.Enqueue(c.Compilation.AssemblyName!);
                    c.ReportDiagnostic(Diagnostic.Create(Rule, c.Symbol.Locations[0], c.Compilation.AssemblyName));
                },
                SymbolKind.NamedType);
        }
    }
#pragma warning restore RS1001, RS1036, RS2008
}
