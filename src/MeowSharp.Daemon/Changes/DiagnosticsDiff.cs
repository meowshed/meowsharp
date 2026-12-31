// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon.Changes;

/// <summary>Which diagnostics a change brought and which it removed. One that only moved is neither.</summary>
internal sealed class DiagnosticsDiff
{
    private readonly IReadOnlyDictionary<string, LineDiff> _files;
    private readonly ILookup<(string, DiagnosticSeverity, string), Diagnostic> _after;
    private readonly HashSet<Diagnostic> _unmatched;

    /// <param name="before">The diagnostics of the old code.</param>
    /// <param name="after">The diagnostics of the new code.</param>
    /// <param name="files">The changed files by path.</param>
    public DiagnosticsDiff(
        IEnumerable<Diagnostic> before, IReadOnlyCollection<Diagnostic> after, IReadOnlyDictionary<string, LineDiff> files)
    {
        _files = files;
        _after = after.ToLookup(Key);
        _unmatched = new HashSet<Diagnostic>(after, ReferenceEqualityComparer.Instance);

        // From the surest sign to the weakest, so that a weak one can't take what a sure one needs.
        var gone = before.ToList();
        gone.RemoveAll(d => Take(d, IsAtSameLine));
        gone.RemoveAll(d => Take(d, HasSameLineText));
        gone.RemoveAll(d => Take(d, IsInSameChange));
        Gone = gone;
        New = [.. after.Where(_unmatched.Contains)];
    }

    public IReadOnlyList<Diagnostic> New { get; }

    public IReadOnlyList<Diagnostic> Gone { get; }

    private static (string Id, DiagnosticSeverity Severity, string Message) Key(Diagnostic diagnostic) =>
        (diagnostic.Id, diagnostic.Severity, diagnostic.GetMessage(null));

    private static (string Path, int Line) Place(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetLineSpan();
        return (span.Path ?? "", span.StartLinePosition.Line);
    }

    private static string? LineText(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree?.GetText().Lines[Place(diagnostic).Line].ToString().Trim();

    private bool Take(Diagnostic old, Func<Diagnostic, Diagnostic, bool> isSame)
    {
        var match = _after[Key(old)].FirstOrDefault(d => _unmatched.Contains(d) && isSame(old, d));
        return match is not null && _unmatched.Remove(match);
    }

    private bool IsAtSameLine(Diagnostic old, Diagnostic @new)
    {
        var (from, to) = (Place(old), Place(@new));
        return from.Path == to.Path
            && (_files.TryGetValue(from.Path, out var file) ? file.NewLineOf(from.Line) : from.Line) == to.Line;
    }

    // Also in another file: a type may have moved there.
    private static bool HasSameLineText(Diagnostic old, Diagnostic @new) =>
        LineText(old) is { } text && text == LineText(@new);

    private bool IsInSameChange(Diagnostic old, Diagnostic @new)
    {
        var (from, to) = (Place(old), Place(@new));
        return from.Path == to.Path && _files.TryGetValue(from.Path, out var file) && file.AreInSameChange(from.Line, to.Line);
    }
}
