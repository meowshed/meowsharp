// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace MeowSharp.Daemon.Caching;

/// <summary>A range of lines and columns in a file.</summary>
internal sealed record SavedLines(string Path, int StartLine, int StartColumn, int EndLine, int EndColumn)
{
    public static SavedLines Of(FileLinePositionSpan span) => new(
        span.Path, span.StartLinePosition.Line, span.StartLinePosition.Character, span.EndLinePosition.Line, span.EndLinePosition.Character);

    public LinePositionSpan ToSpan() => new(new LinePosition(StartLine, StartColumn), new LinePosition(EndLine, EndColumn));
}

/// <summary>A place in a file. Mapped is where a `#line` directive says it is.</summary>
internal sealed record SavedLocation(int Start, int Length, SavedLines Lines, SavedLines? Mapped)
{
    public static SavedLocation? Of(Location location)
    {
        if (location.Kind is not (LocationKind.SourceFile or LocationKind.ExternalFile))
        {
            return null;
        }

        var mapped = location.GetMappedLineSpan();
        return new SavedLocation(
            location.SourceSpan.Start,
            location.SourceSpan.Length,
            SavedLines.Of(location.GetLineSpan()),
            mapped.HasMappedPath ? SavedLines.Of(mapped) : null);
    }

    /// <param name="trees">The syntax of the files that the project has. Generated code isn't among them.</param>
    public Location Open(IReadOnlyDictionary<string, SyntaxTree> trees)
    {
        var span = new TextSpan(Start, Length);
        return trees.TryGetValue(Lines.Path, out var tree) ? Location.Create(tree, span)
            : Mapped is null ? Location.Create(Lines.Path, span, Lines.ToSpan())
            : Location.Create(Lines.Path, span, Lines.ToSpan(), Mapped.Path, Mapped.ToSpan());
    }
}

/// <summary>A diagnostic in a form that can be stored.</summary>
internal sealed record SavedDiagnostic(
    string Id,
    string Category,
    string Message,
    DiagnosticSeverity Severity,
    DiagnosticSeverity DefaultSeverity,
    bool IsEnabledByDefault,
    int WarningLevel,
    string Title,
    string Description,
    string HelpLink,
    IReadOnlyList<string> Tags,
    IReadOnlyDictionary<string, string?> Properties,
    SavedLocation? Location,
    IReadOnlyList<SavedLocation> Others)
{
    public static SavedDiagnostic Of(Diagnostic diagnostic) => new(
        diagnostic.Id,
        diagnostic.Descriptor.Category,
        diagnostic.GetMessage(null),
        diagnostic.Severity,
        diagnostic.DefaultSeverity,
        diagnostic.Descriptor.IsEnabledByDefault,
        diagnostic.WarningLevel,
        $"{diagnostic.Descriptor.Title}",
        $"{diagnostic.Descriptor.Description}",
        diagnostic.Descriptor.HelpLinkUri,
        [.. diagnostic.Descriptor.CustomTags],
        diagnostic.Properties,
        SavedLocation.Of(diagnostic.Location),
        [.. diagnostic.AdditionalLocations.Select(SavedLocation.Of).OfType<SavedLocation>()]);

    /// <summary>The diagnostics of a project as they were, in its current syntax.</summary>
    public static async Task<ImmutableArray<Diagnostic>> OpenAsync(
        IReadOnlyCollection<SavedDiagnostic> saved, Project project, CancellationToken cancellationToken)
    {
        var files = saved.SelectMany(d => d.Others.Append(d.Location)).OfType<SavedLocation>().Select(l => l.Lines.Path).ToHashSet();
        var trees = new Dictionary<string, SyntaxTree>(StringComparer.Ordinal);
        foreach (var document in project.Documents.Where(d => d.FilePath is { } path && files.Contains(path)))
        {
            if (await document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false) is { } tree)
            {
                trees.TryAdd(document.FilePath!, tree);
            }
        }

        return [.. saved.Select(d => d.Open(trees))];
    }

    private Diagnostic Open(IReadOnlyDictionary<string, SyntaxTree> trees) => Diagnostic.Create(
        Id,
        Category,
        Message,
        Severity,
        DefaultSeverity,
        IsEnabledByDefault,

        // Roslyn wants 0 for an error and nothing else.
        Severity == DiagnosticSeverity.Error ? 0 : Math.Max(1, WarningLevel),
        Title,
        Description,
        HelpLink,
        Location?.Open(trees) ?? Microsoft.CodeAnalysis.Location.None,
        Others.Select(l => l.Open(trees)),
        Tags,
        Properties.ToImmutableDictionary());
}
