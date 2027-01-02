// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using Microsoft.VisualStudio.SolutionPersistence.Serializer;

namespace MeowSharp.Daemon;

/// <summary>Which projects a build of the solution leaves out. Roslyn loads them like the others.</summary>
internal static class SolutionBuild
{
    /// <summary>The project files that a build without options leaves out.</summary>
    /// <param name="path">A solution, a filter of one, or a project.</param>
    /// <param name="cancellationToken">Cancels reading.</param>
    public static async Task<IReadOnlySet<string>> FindExcludedAsync(string path, CancellationToken cancellationToken)
    {
        path = FilteredBy(path).FirstOrDefault(path);

        if (SolutionSerializers.GetSerializerByMoniker(path) is not { } serializer)
        {
            return new HashSet<string>();
        }

        // The same choice as MSBuild's when the command line names no configuration.
        var solution = await serializer.OpenAsync(path, cancellationToken).ConfigureAwait(false);
        var configuration = Prefer(solution.BuildTypes, "Debug");
        var platform = Prefer(solution.Platforms, "Mixed Platforms", "Any CPU");
        return solution.SolutionProjects
            .Where(p => !p.GetProjectConfiguration(configuration, platform).Build)
            .Select(p => Combine(path, p.FilePath))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The solution of a filter, or nothing when the path isn't a filter.</summary>
    public static IEnumerable<string> FilteredBy(string path)
    {
        if (!path.EndsWith(".slnf", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        using var filter = JsonDocument.Parse(File.ReadAllBytes(path));
        return [Combine(path, filter.RootElement.GetProperty("solution").GetProperty("path").GetString()!)];
    }

    private static string Prefer(IReadOnlyList<string> existing, params string[] preferred) =>
        preferred.FirstOrDefault(p => existing.Contains(p, StringComparer.OrdinalIgnoreCase)) ?? existing[0];

    private static string Combine(string solution, string file) =>
        Path.GetFullPath(file.Replace('\\', Path.DirectorySeparatorChar), Path.GetDirectoryName(solution)!);
}
