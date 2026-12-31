// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace MeowSharp.Daemon.Changes;

/// <summary>Lets a changed solution tell which snapshot it was made from.</summary>
/// <remarks>
/// Roslyn doesn't link a changed solution to its origin, and without it a write couldn't tell a change of the script
/// from one that somebody else made on disk since. What a solution refers to is inherited by every change of it, so
/// each snapshot gets a reference to analyzers that has none and only remembers the snapshot.
/// </remarks>
internal sealed class SnapshotMarker : AnalyzerReference
{
    private Solution? _snapshot;

    public override string? FullPath => null;

    public override object Id => this;

    /// <summary>The solution as a new snapshot.</summary>
    public static Solution Mark(Solution solution)
    {
        var marker = new SnapshotMarker();
        return marker._snapshot = solution.WithAnalyzerReferences([marker]);
    }

    /// <summary>The snapshot that a solution was made from.</summary>
    public static Solution OriginOf(Solution changed) =>
        changed.AnalyzerReferences.OfType<SnapshotMarker>().FirstOrDefault()?._snapshot
        ?? throw new ArgumentException("This solution wasn't made from Solution. Start from Solution and change that.");

    public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzers(string language) => [];

    public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzersForAllLanguages() => [];
}
