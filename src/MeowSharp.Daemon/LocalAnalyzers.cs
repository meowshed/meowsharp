// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace MeowSharp.Daemon;

/// <summary>Loads the analyzers that the user builds, so that a new build of one takes effect.</summary>
/// <remarks>
/// Roslyn's own loader keeps the first version of a file for the life of the process. This one belongs to one load of a
/// solution. It reads files into memory, so a build can overwrite them. A session can hold on to an old solution, so
/// nothing unloads the analyzers but the garbage collector.
/// </remarks>
internal sealed class LocalAnalyzers : IAnalyzerAssemblyLoader
{
    private readonly Context _context = new();

    /// <summary>Replaces the references to analyzers that are built by the solution or lie in its directory.</summary>
    public Solution Use(Solution solution, string root)
    {
        var built = solution.Projects.Select(p => p.OutputFilePath).OfType<string>().ToHashSet();
        var replaced = new Dictionary<string, AnalyzerReference>();
        foreach (var project in solution.Projects)
        {
            var references = project.AnalyzerReferences
                .Select(r => r is AnalyzerFileReference { FullPath: var path } && (built.Contains(path) || IsBelow(root, path))
                    ? replaced.TryGetValue(path, out var known) ? known : replaced[path] = new AnalyzerFileReference(path, this)
                    : r)
                .ToList();
            solution = solution.WithProjectAnalyzerReferences(project.Id, references);
        }

        return solution;
    }

    public void AddDependencyLocation(string fullPath) => _context.Files[Path.GetFileNameWithoutExtension(fullPath)] = fullPath;

    public Assembly LoadFromPath(string fullPath) => _context.LoadFile(fullPath);

    private static bool IsBelow(string root, string path) =>
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private sealed class Context() : AssemblyLoadContext("local analyzers", isCollectible: true)
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, Assembly> _loaded = [];

        /// <summary>The path of each analyzer file by its assembly name.</summary>
        public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Assembly LoadFile(string path)
        {
            lock (_gate)
            {
                if (!_loaded.TryGetValue(path, out var assembly))
                {
                    using var content = new MemoryStream(File.ReadAllBytes(path));
                    _loaded[path] = assembly = LoadFromStream(content);
                }

                return assembly;
            }
        }

        // Null leaves it to the default context, which has Roslyn and .NET.
        protected override Assembly? Load(AssemblyName assemblyName) =>
            Files.TryGetValue(assemblyName.Name!, out var path) && File.Exists(path) ? LoadFile(path) : null;
    }
}
