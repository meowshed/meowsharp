// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using MeowSharp.Protocol;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MeowSharp.Daemon;

/// <summary>The solutions the daemon has loaded, by the path of their file. Any thread may use it.</summary>
internal sealed class SolutionStore(DaemonLog log, TimeProvider time) : IDisposable
{
    private static readonly TimeSpan MaxIdle = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(1);

    private DateTimeOffset _collected = time.GetUtcNow();
    private readonly ConcurrentDictionary<string, LoadedSolution> _solutions = new(StringComparer.Ordinal);

    /// <summary>The solution a path means. It is loaded at its first refresh.</summary>
    public LoadedSolution Get(string path) =>
        _solutions.GetOrAdd(SolutionLocator.Find(path), file => new LoadedSolution(file, log, time));

    /// <summary>
    /// Unloads the solutions that nothing used for a while, and returns unused memory to the system when no request came
    /// for a minute. Diagnostics of a large solution leave gigabytes, and .NET keeps them until it needs memory.
    /// </summary>
    /// <param name="isInUse">Whether a session still works with the solution at a path.</param>
    public void FreeMemory(Predicate<string> isInUse)
    {
        var now = time.GetUtcNow();
        foreach (var solution in _solutions.Values.Where(s => s.IsLoaded && now - s.LastUsed > MaxIdle && !isInUse(s.Path)))
        {
            solution.Unload();
            _collected = default;
        }

        var used = _solutions.Values.Select(s => s.LastUsed).DefaultIfEmpty().Max();
        if (used > _collected && now - used >= Quiet)
        {
            _collected = now;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        }
    }

    public async Task<StatusResponse> StatusAsync(string path, CancellationToken cancellationToken)
    {
        var loaded = Get(path);
        var snapshot = await loaded.RefreshAsync(cancellationToken).ConfigureAwait(false);
        var projects = await Task.WhenAll(snapshot.Solution.Projects.Select(p => DescribeAsync(p, cancellationToken)))
            .ConfigureAwait(false);
        return new StatusResponse(
            Environment.ProcessId,
            loaded.Path,
            snapshot.Loads,
            [.. projects.OrderBy(p => p.Name, StringComparer.Ordinal)],
            snapshot.Problems,
            snapshot.NotBuiltNote,
            Environment.WorkingSet);
    }

    public void Dispose()
    {
        foreach (var solution in _solutions.Values)
        {
            solution.Dispose();
        }
    }

    private static async Task<LoadedProject> DescribeAsync(Project project, CancellationToken cancellationToken)
    {
        var types = 0;
        var documents = project.Documents.Where(d => !SourceFiles.IsBuildOutput(d.FilePath)).ToList();
        foreach (var document in documents)
        {
            var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            types += root?.DescendantNodes().Count(n => n is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax) ?? 0;
        }

        return new LoadedProject(project.Name, documents.Count, types);
    }
}
