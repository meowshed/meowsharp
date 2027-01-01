// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using MeowSharp.Daemon.Caching;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace MeowSharp.Daemon;

/// <summary>The errors and warnings that a build reports for source files, without a build.</summary>
/// <remarks>
/// The compiler, the analyzers, and the source generators run with the settings of each project. A build stops at the
/// first kind of error it meets, and this doesn't, so code with errors can show more here.
/// What a project reports is kept as long as Roslyn keeps its compilation, which it does until the project or something
/// it depends on changes. It is also kept on disk for the next daemon.
/// </remarks>
internal static class BuildDiagnostics
{
    private static readonly ConditionalWeakTable<Compilation, Known> Results = [];
    private static readonly ConditionalWeakTable<AnalyzerReference, object> Failed = [];

    /// <summary>The diagnostics of the projects, ordered by place, each once however many projects report it.</summary>
    public static async Task<ImmutableArray<Diagnostic>> GetAsync(
        IEnumerable<Project> projects, DiagnosticSeverity minimum, CancellationToken cancellationToken)
    {
        var fingerprints = new ProjectFingerprints();
        var found = await Task.WhenAll(projects.Select(p => Task.Run(() => GetAsync(p, fingerprints, cancellationToken), cancellationToken)))
            .ConfigureAwait(false);
        return
        [
            .. found.SelectMany(d => d)
                .Where(d => d.Severity >= minimum && !d.IsSuppressed)
                .DistinctBy(d => (d.Id, d.Severity, d.Location.GetLineSpan(), d.GetMessage(null)))
                .OrderBy(d => d.Location.GetLineSpan().Path, StringComparer.Ordinal)
                .ThenBy(d => d.Location.SourceSpan.Start),
        ];
    }

    /// <summary>
    /// Analyzers built by the solution itself whose file is missing or older than their source. They report what their
    /// old code says.
    /// </summary>
    public static IEnumerable<string> FindOldAnalyzers(Solution solution)
    {
        var used = solution.Projects.SelectMany(p => p.AnalyzerReferences).Select(r => r.FullPath).OfType<string>().ToHashSet();
        foreach (var project in solution.Projects.Where(p => p.OutputFilePath is { } output && used.Contains(output)))
        {
            var output = project.OutputFilePath!;
            if (!File.Exists(output))
            {
                yield return $"The analyzer {project.Name} isn't built, so its diagnostics are missing. Build it.";
            }
            else if (project.Documents.Any(d => d.FilePath is { } file && File.GetLastWriteTimeUtc(file) > File.GetLastWriteTimeUtc(output)))
            {
                yield return $"The analyzer {project.Name} is older than its source, so its diagnostics are those of the old code. Build it.";
            }
        }
    }

    /// <summary>Notes that an analyzer didn't load, so that an incomplete result isn't kept for other daemons.</summary>
    public static void NoteFailure(AnalyzerReference analyzer) => Failed.AddOrUpdate(analyzer, analyzer);

    private static async Task<IEnumerable<Diagnostic>> GetAsync(
        Project project, ProjectFingerprints fingerprints, CancellationToken cancellationToken)
    {
        if (project.TryGetCompilation(out var ready) && Results.TryGetValue(ready, out var kept) && kept.IsFor(project))
        {
            return kept.Diagnostics;
        }

        // Without a compilation, this also saves compiling the project and what it depends on.
        var name = await fingerprints.GetAsync(project, cancellationToken).ConfigureAwait(false);
        if (name is not null && DiskCache.Read<List<SavedDiagnostic>>(name) is { } saved)
        {
            return await SavedDiagnostic.OpenAsync(saved, project, cancellationToken).ConfigureAwait(false);
        }

        if (await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is not CSharpCompilation compilation)
        {
            return [];
        }

        // The compilation stands for the code, the references, and the compiler's settings of the project.
        if (Results.TryGetValue(compilation, out var known) && known.IsFor(project))
        {
            return known.Diagnostics;
        }

        var found = await FindAsync(project, compilation, cancellationToken).ConfigureAwait(false);
        Results.AddOrUpdate(compilation, new Known(project.AnalyzerOptions, project.AnalyzerReferences, found));

        // AD0001 is the crash of an analyzer, which may not happen again.
        if (name is not null && !project.AnalyzerReferences.Any(r => Failed.TryGetValue(r, out _)) && found.All(d => d.Id != "AD0001"))
        {
            DiskCache.Write(name, found.Where(d => !d.IsSuppressed).Select(SavedDiagnostic.Of).ToList());
        }

        return found;
    }

    private static async Task<ImmutableArray<Diagnostic>> FindAsync(
        Project project, CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        var analyzers = project.AnalyzerReferences.SelectMany(r => r.GetAnalyzers(project.Language)).ToImmutableArray();

        // Without a handler for exceptions, a crash of an analyzer becomes the warning AD0001, as in a build.
        var diagnostics = analyzers.IsEmpty
            ? compilation.GetDiagnostics(cancellationToken)
            : await compilation
                .WithAnalyzers(analyzers, new CompilationWithAnalyzersOptions(project.AnalyzerOptions, null, true, false))
                .GetAllDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
        return [.. diagnostics, .. await FromGeneratorsAsync(project, compilation, cancellationToken).ConfigureAwait(false)];
    }

    // Roslyn's workspace keeps the code of the generators but not what they report, so they run once more for it.
    private static async Task<ImmutableArray<Diagnostic>> FromGeneratorsAsync(
        Project project, CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        var generators = project.AnalyzerReferences.SelectMany(r => r.GetGenerators(project.Language)).ToList();
        if (generators.Count == 0)
        {
            return [];
        }

        var trees = new List<SyntaxTree>();
        foreach (var document in await project.GetSourceGeneratedDocumentsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false) is { } tree)
            {
                trees.Add(tree);
            }
        }

        return CSharpGeneratorDriver
            .Create(
                generators,
                project.AnalyzerOptions.AdditionalFiles,
                (CSharpParseOptions?)project.ParseOptions,
                project.AnalyzerOptions.AnalyzerConfigOptionsProvider)
            .RunGenerators(compilation.RemoveSyntaxTrees(trees), cancellationToken)
            .GetRunResult()
            .Diagnostics;
    }

    /// <summary>What one compilation reported, and the rest of what that depended on.</summary>
    private sealed record Known(
        AnalyzerOptions Options, IReadOnlyList<AnalyzerReference> Analyzers, ImmutableArray<Diagnostic> Diagnostics)
    {
        // Roslyn replaces the options when an additional file or an .editorconfig changes.
        public bool IsFor(Project project) =>
            ReferenceEquals(Options, project.AnalyzerOptions) && Analyzers.SequenceEqual(project.AnalyzerReferences);
    }
}
