// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using MeowSharp.Daemon.Caching;
using MeowSharp.Daemon.Scripting;
using MeowSharp.Protocol;
using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon.Changes;

/// <summary>Tells which errors and warnings are new since an earlier point, however the code was edited.</summary>
/// <remarks>
/// A point has only what the diagnostics said and no code, so that it costs little memory and outlives the daemon.
/// Any thread may use it.
/// </remarks>
internal sealed class EditCheck(SolutionStore solutions)
{
    // Points that couldn't be written to the cache live as long as the daemon.
    private readonly ConcurrentDictionary<string, Point> _points = new(StringComparer.Ordinal);

    public async Task<CheckResponse> RunAsync(CheckRequest request, CancellationToken cancellationToken)
    {
        var loaded = solutions.Get(request.Path);
        var snapshot = await loaded.RefreshAsync(cancellationToken).ConfigureAwait(false);
        var projects = snapshot.Solution.Projects.Where(p => p.FilePath is null || !snapshot.NotBuilt.Contains(p.FilePath));
        var diagnostics = await BuildDiagnostics.GetAsync(projects, DiagnosticSeverity.Warning, cancellationToken).ConfigureAwait(false);

        // Analyzers that don't load say so only when they are first used.
        var now = (await loaded.RefreshAsync(cancellationToken).ConfigureAwait(false)).BuildMessages;
        List<string> messages = [.. now, .. BuildDiagnostics.FindOldAnalyzers(snapshot.Solution)];
        var key = DiskCache.Key("point", loaded.Path);
        var point = request.Start ? null : _points.GetValueOrDefault(key) ?? DiskCache.Read<Point>(key);
        if (point is null)
        {
            point = new Point([.. diagnostics.Select(Said.By)], messages);
            if (DiskCache.Write(key, point))
            {
                _points.TryRemove(key, out _);
            }
            else
            {
                _points[key] = point;
            }

            return new CheckResponse(IsNewPoint: true, diagnostics.Length, [], [], snapshot.Problems);
        }

        var writer = new ResultWriter(Path.GetDirectoryName(loaded.Path)!);
        return new CheckResponse(
            IsNewPoint: false,
            diagnostics.Length,
            [.. FindNew(point.Diagnostics, diagnostics).Select(d => writer.Describe(d))],
            [.. messages.Except(point.Messages)],
            snapshot.Problems);
    }

    /// <summary>The diagnostics without a counterpart in the old ones. One that only moved has one.</summary>
    private static List<Diagnostic> FindNew(IEnumerable<Said> before, IEnumerable<Diagnostic> after)
    {
        var old = before;
        var left = after.Select(d => (Diagnostic: d, Said: Said.By(d))).ToList();

        // From the surest sign to the weakest, so that a weak one can't take what a sure one needs.
        foreach (var simplify in new Func<Said, Said>[] { s => s, s => s with { Path = "" }, s => s with { Line = "" } })
        {
            var counts = old.GroupBy(simplify).ToDictionary(g => g.Key, g => new Queue<Said>(g));
            left.RemoveAll(d => counts.TryGetValue(simplify(d.Said), out var same) && same.TryDequeue(out _));
            old = [.. counts.Values.SelectMany(q => q)];
        }

        return [.. left.Select(d => d.Diagnostic)];
    }

    /// <summary>What was known at a point.</summary>
    private sealed record Point(IReadOnlyList<Said> Diagnostics, IReadOnlyList<string> Messages);

    /// <summary>What a diagnostic says, without the number of its line, which changes with every edit above it.</summary>
    private sealed record Said(string Id, DiagnosticSeverity Severity, string Message, string Path, string Line)
    {
        public static Said By(Diagnostic diagnostic)
        {
            var span = diagnostic.Location.GetLineSpan();
            var line = diagnostic.Location.SourceTree?.GetText().Lines[span.StartLinePosition.Line].ToString().Trim();
            return new Said(diagnostic.Id, diagnostic.Severity, diagnostic.GetMessage(null), span.Path ?? "", line ?? "");
        }
    }
}
