// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using MeowSharp.Protocol;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MeowSharp.Daemon;

/// <summary>The solutions the daemon has loaded, by the path of their file. Any thread may use it.</summary>
internal sealed class SolutionStore(DaemonLog log) : IDisposable
{
    private readonly ConcurrentDictionary<string, LoadedSolution> _solutions = new(StringComparer.Ordinal);

    /// <summary>The solution a path means. It is loaded at its first refresh.</summary>
    public LoadedSolution Get(string path) =>
        _solutions.GetOrAdd(SolutionLocator.Find(path), file => new LoadedSolution(file, log));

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
            snapshot.NotBuiltNote);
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
