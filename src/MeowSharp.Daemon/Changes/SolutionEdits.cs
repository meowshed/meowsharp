// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Changes;

/// <summary>Compares solutions and writes changed ones.</summary>
internal static class SolutionEdits
{
    /// <summary>Compares two solutions by their files, so they may come from different loads.</summary>
    public static async Task<ChangeReport> CompareAsync(
        string root, Solution before, Solution after, bool written, CancellationToken cancellationToken)
    {
        var files = await FilesAsync(before, after, cancellationToken).ConfigureAwait(false);
        return await ReportAsync(root, before, after, files, written, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes what a script changed.</summary>
    /// <exception cref="IOException">Nothing was written. The message says why.</exception>
    public static async Task<ChangeReport> WriteAsync(string root, Solution changed, CancellationToken cancellationToken)
    {
        var origin = SnapshotMarker.OriginOf(changed);
        RefuseProjectChanges(origin, changed);
        changed = await CompleteAsync(changed, cancellationToken).ConfigureAwait(false);
        var files = await FilesAsync(origin, changed, cancellationToken).ConfigureAwait(false);
        var report = await ReportAsync(root, origin, changed, files, written: true, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        FileWriter.Write(files);
        return report;
    }

    /// <summary>
    /// The solution as it will be on disk: every document has a path, built syntax is
    /// formatted, all documents of a file have the same text, and
    /// encodings and line endings are those of the old file.
    /// </summary>
    public static async Task<Solution> CompleteAsync(Solution changed, CancellationToken cancellationToken)
    {
        var origin = SnapshotMarker.OriginOf(changed);
        changed = await CleanUpAsync(origin, AddPaths(changed), cancellationToken).ConfigureAwait(false);
        var old = origin.ByFile();
        foreach (var (path, documents) in changed.ByFile())
        {
            var before = old.TryGetValue(path, out var known)
                ? await known[0].GetTextAsync(cancellationToken).ConfigureAwait(false)
                : null;
            var texts = await Task.WhenAll(documents.Select(d => d.GetTextAsync(cancellationToken))).ConfigureAwait(false);
            var edited = texts.Where(t => before is null || !(ReferenceEquals(t, before) || t.ContentEquals(before)))
                .DistinctBy(t => t.ToString()).ToList();
            if (edited.Count == 0)
            {
                continue;
            }

            if (edited.Count > 1)
            {
                throw new ArgumentException($"{path} belongs to several projects and was changed differently in them.");
            }

            var model = before ?? await FirstTextAsync(origin.GetProject(documents[0].Project.Id), cancellationToken).ConfigureAwait(false);
            var text = LikeModel(edited[0], model);
            foreach (var document in documents)
            {
                changed = changed.WithText(document.Id, text);
            }

            // The other target frameworks of a project will compile a new file too.
            var project = documents[0].Project;
            if (before is null && documents[0] is Document)
            {
                foreach (var other in changed.Projects.Where(p => p.FilePath == project.FilePath && p.Documents.All(d => d.FilePath != path)).ToList())
                {
                    changed = changed.AddDocument(DocumentId.CreateNewId(other.Id), documents[0].Name, text, documents[0].Folders, path);
                }
            }
        }

        return changed;
    }

    // Syntax that a script builds has no spaces until something formats it, and long names where short ones do. This
    // changes only what the annotations of Roslyn's factories and editors mark, not the code around it.
    private static async Task<Solution> CleanUpAsync(Solution origin, Solution changed, CancellationToken cancellationToken)
    {
        var edited = changed.GetChanges(origin).GetProjectChanges()
            .SelectMany(p => p.GetChangedDocuments().Concat(p.GetAddedDocuments())).ToList();
        foreach (var id in edited)
        {
            var document = changed.GetDocument(id)!;
            document = await Simplifier.ReduceAsync(document, Simplifier.Annotation, cancellationToken: cancellationToken).ConfigureAwait(false);
            document = await Formatter.FormatAsync(document, Formatter.Annotation, cancellationToken: cancellationToken).ConfigureAwait(false);
            document = await Formatter.FormatAsync(document, SyntaxAnnotation.ElasticAnnotation, cancellationToken: cancellationToken).ConfigureAwait(false);
            changed = document.Project.Solution;
        }

        return changed;
    }

    private static Solution AddPaths(Solution changed)
    {
        foreach (var document in changed.Projects.SelectMany(p => p.Documents).Where(d => d.FilePath is null).ToList())
        {
            var home = Path.GetDirectoryName(document.Project.FilePath)
                ?? throw new ArgumentException($"{document.Name} has no path, and its project has none either.");
            changed = changed.WithDocumentFilePath(document.Id, Path.Combine([home, .. document.Folders, document.Name]));
        }

        return changed;
    }

    private static async Task<SourceText?> FirstTextAsync(Project? project, CancellationToken cancellationToken) =>
        project?.Documents.FirstOrDefault(d => !SourceFiles.IsBuildOutput(d.FilePath)) is { } document
            ? await document.GetTextAsync(cancellationToken).ConfigureAwait(false)
            : null;

    private static SourceText LikeModel(SourceText text, SourceText? model)
    {
        var content = text.ToString();
        var endings = model?.Lines.Where(l => l.EndIncludingLineBreak > l.End)
            .Select(l => model.ToString(TextSpan.FromBounds(l.End, l.EndIncludingLineBreak))).Distinct().Take(2).ToList();

        // A file with mixed endings keeps what the script made of it.
        if (endings is null or [] or [_])
        {
            content = content.ReplaceLineEndings(endings is [var only] ? only : "\n");
        }

        return SourceText.From(content, model?.Encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static async Task<List<FileChange>> FilesAsync(Solution before, Solution after, CancellationToken cancellationToken)
    {
        var (old, @new) = (before.ByFile(), after.ByFile());
        var changes = new List<FileChange>();
        foreach (var path in old.Keys.Union(@new.Keys).Order(StringComparer.Ordinal))
        {
            var from = old.TryGetValue(path, out var a) ? await a[0].GetTextAsync(cancellationToken).ConfigureAwait(false) : null;
            var to = @new.TryGetValue(path, out var b) ? await b[0].GetTextAsync(cancellationToken).ConfigureAwait(false) : null;
            if (!ReferenceEquals(from, to) && (from is null || to is null || !from.ContentEquals(to)))
            {
                changes.Add(new FileChange(path, from, to));
            }
        }

        return changes;
    }

    private static async Task<ChangeReport> ReportAsync(
        string root, Solution before, Solution after, List<FileChange> files, bool written, CancellationToken cancellationToken)
    {
        var (old, @new) = AffectedProjects(before, after);
        var was = await BuildDiagnostics.GetAsync(old, DiagnosticSeverity.Warning, cancellationToken).ConfigureAwait(false);
        var now = await BuildDiagnostics.GetAsync(@new, DiagnosticSeverity.Warning, cancellationToken).ConfigureAwait(false);
        return new ChangeReport(root, files, new DiagnosticsDiff(was, now, files.ToDictionary(f => f.Path, f => f.Lines)), written);
    }

    /// <summary>The changed projects and all that depend on them, or every project when the loads differ.</summary>
    private static (IEnumerable<Project> Before, IEnumerable<Project> After) AffectedProjects(Solution before, Solution after)
    {
        if (!before.ProjectIds.ToHashSet().SetEquals(after.ProjectIds))
        {
            return (before.Projects, after.Projects);
        }

        var graph = after.GetProjectDependencyGraph();
        var ids = after.GetChanges(before).GetProjectChanges().Select(c => c.ProjectId)
            .SelectMany(id => graph.GetProjectsThatTransitivelyDependOnThisProject(id).Append(id))
            .ToHashSet();
        return (ids.Select(id => before.GetProject(id)!), ids.Select(id => after.GetProject(id)!));
    }

    private static void RefuseProjectChanges(Solution origin, Solution changed)
    {
        var changes = changed.GetChanges(origin);
        var project = changes.GetAddedProjects().Concat(changes.GetRemovedProjects()).FirstOrDefault()
            ?? changes.GetProjectChanges().Where(c =>
                c.GetAddedMetadataReferences().Any() || c.GetRemovedMetadataReferences().Any()
                || c.GetAddedProjectReferences().Any() || c.GetRemovedProjectReferences().Any()
                || c.GetAddedAnalyzerReferences().Any() || c.GetRemovedAnalyzerReferences().Any()
                || c.OldProject.CompilationOptions != c.NewProject.CompilationOptions
                || c.OldProject.ParseOptions != c.NewProject.ParseOptions).Select(c => c.NewProject).FirstOrDefault();
        if (project is not null)
        {
            throw new ArgumentException(
                $"Nothing was written. The change of {project.Name} isn't only in its files. Edit the project file for references and options.");
        }
    }
}
