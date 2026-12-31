// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Changes;

/// <summary>The files of a solution, whichever kind of document they are.</summary>
internal static class SolutionTexts
{
    public static IEnumerable<TextDocument> TextDocuments(this Project project) =>
        [.. project.Documents, .. project.AdditionalDocuments, .. project.AnalyzerConfigDocuments];

    public static Solution WithText(this Solution solution, DocumentId id, SourceText text) =>
        solution.GetDocument(id) is not null ? solution.WithDocumentText(id, text)
        : solution.GetAdditionalDocument(id) is not null ? solution.WithAdditionalDocumentText(id, text)
        : solution.WithAnalyzerConfigDocumentText(id, text);

    /// <summary>The documents of each file, without those that a build generates. A file can belong to many projects.</summary>
    public static Dictionary<string, List<TextDocument>> ByFile(this Solution solution) =>
        solution.Projects.SelectMany(TextDocuments)
            .Where(d => d.FilePath is not null && !SourceFiles.IsBuildOutput(d.FilePath))
            .GroupBy(d => d.FilePath!)
            .ToDictionary(g => g.Key, g => g.ToList());
}
