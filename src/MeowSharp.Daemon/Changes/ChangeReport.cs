// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon.Changes;

/// <summary>What differs between two states of the code. It prints as a summary, the diagnostics, and the diff.</summary>
public sealed class ChangeReport
{
    private readonly string _root;
    private readonly IReadOnlyList<FileChange> _files;
    private readonly bool _written;

    internal ChangeReport(string root, IReadOnlyList<FileChange> files, DiagnosticsDiff diagnostics, bool written)
    {
        _root = root;
        _files = files;
        _written = written;
        NewDiagnostics = diagnostics.New;
        GoneDiagnostics = diagnostics.Gone;
    }

    /// <summary>The full paths of the files that differ.</summary>
    public IReadOnlyList<string> Files => [.. _files.Select(f => f.Path)];

    /// <summary>The errors and warnings that weren't there before.</summary>
    public IReadOnlyList<Diagnostic> NewDiagnostics { get; }

    /// <summary>The errors and warnings that are no longer there.</summary>
    public IReadOnlyList<Diagnostic> GoneDiagnostics { get; }

    /// <summary>The differences of the files in the unified format.</summary>
    public string Diff => string.Concat(_files.Select(Describe));

    /// <inheritdoc/>
    public override string ToString()
    {
        // The diff comes last, because a long answer is cut at its end.
        var text = new StringBuilder();
        text.Append(null, $"{_files.Count} file(s) differ{(_written ? ", written" : "")}. ");
        text.Append(null, $"Diagnostics: {NewDiagnostics.Count} new, {GoneDiagnostics.Count} gone.\n");
        var writer = new Scripting.ResultWriter(_root);
        foreach (var (label, diagnostics) in new[] { ("NEW", NewDiagnostics), ("GONE", GoneDiagnostics) })
        {
            foreach (var diagnostic in diagnostics)
            {
                text.Append(null, $"{label} {writer.Describe(diagnostic)}\n");
            }
        }

        return text.Append(Diff).ToString().TrimEnd('\n');
    }

    private string Describe(FileChange file)
    {
        var path = Path.GetRelativePath(_root, file.Path);
        var lines = file.Lines.ToString();
        return $"--- {(file.Before is null ? "/dev/null" : path)}\n+++ {(file.After is null ? "/dev/null" : path)}\n"
            + (lines.Length > 0 ? lines : "(only line endings, the end of the file, or the encoding differ)\n");
    }
}
