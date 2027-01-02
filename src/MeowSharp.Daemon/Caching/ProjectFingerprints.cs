// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon.Caching;

/// <summary>Names a project by everything that decides what the compiler and the analyzers report about it.</summary>
/// <remarks>One object serves one question, because it looks at each file on disk only once.</remarks>
internal sealed class ProjectFingerprints
{
    private static readonly DateTime Started = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    private readonly ConcurrentDictionary<ProjectId, Lazy<Task<string?>>> _known = [];
    private readonly ConcurrentDictionary<string, string?> _files = new(StringComparer.Ordinal);

    /// <summary>The name, or null when something isn't known well enough to keep a result for another daemon.</summary>
    public Task<string?> GetAsync(Project project, CancellationToken cancellationToken) =>
        _known.GetOrAdd(project.Id, _ => new Lazy<Task<string?>>(() => ComputeAsync(project, cancellationToken))).Value;

    private async Task<string?> ComputeAsync(Project project, CancellationToken cancellationToken)
    {
        if (!DiskCache.IsOn || SavedOptions.Of(project) is not { } options)
        {
            return null;
        }

        List<string?> parts =
        [
            "diagnostics",
            $"{typeof(ProjectFingerprints).Module.ModuleVersionId}",
            $"{typeof(Compilation).Module.ModuleVersionId}",
            CultureInfo.CurrentUICulture.Name,
            project.FilePath,
            project.AssemblyName,
            JsonSerializer.Serialize(options),
        ];
        foreach (var (kind, documents) in new (string, IEnumerable<TextDocument>)[]
        {
            ("code", project.Documents), ("additional", project.AdditionalDocuments), ("config", project.AnalyzerConfigDocuments),
        })
        {
            parts.Add(kind);
            foreach (var document in documents)
            {
                var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
                parts.Add($"{document.FilePath ?? document.Name} {Convert.ToHexString(text.GetContentHash().AsSpan())}");
            }
        }

        foreach (var reference in project.MetadataReferences)
        {
            if ((reference as PortableExecutableReference)?.FilePath is not { } path || _files.GetOrAdd(path, _ => ContentOf((PortableExecutableReference)reference)) is not { } content)
            {
                return null;
            }

            parts.Add($"{content} {reference.Properties.EmbedInteropTypes} {Names(reference.Properties.Aliases)}");
        }

        foreach (var reference in project.AnalyzerReferences)
        {
            // An analyzer can use the files beside it.
            if (reference.FullPath is not { } path || Path.GetDirectoryName(path) is not { } home || !Directory.Exists(home))
            {
                return null;
            }

            foreach (var file in Directory.GetFiles(home, "*.dll").Order(StringComparer.Ordinal).Prepend(path))
            {
                if (LookOf(file) is not { } look)
                {
                    return null;
                }

                parts.Add(look);
            }
        }

        foreach (var reference in project.ProjectReferences)
        {
            if (project.Solution.GetProject(reference.ProjectId) is not { } other
                || await GetAsync(other, cancellationToken).ConfigureAwait(false) is not { } name)
            {
                return null;
            }

            parts.Add($"{name} {reference.EmbedInteropTypes} {Names(reference.Aliases)}");
        }

        return DiskCache.Key(parts);
    }

    private static string Names(System.Collections.Immutable.ImmutableArray<string> aliases) =>
        aliases.IsDefaultOrEmpty ? "" : string.Join(',', aliases);

    // The disk can have another file by now, and this is about the one that was compiled. Each compilation has an ID.
    private static string? ContentOf(PortableExecutableReference reference)
    {
        try
        {
            return reference.GetMetadata() is AssemblyMetadata assembly
                ? string.Join(' ', assembly.GetModules().Select(m => $"{m.Name} {m.GetModuleVersionId()}"))
                : null;
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // This process can still use the old content of a file that changed after it started. Its results would then be
    // kept under the name of the new content.
    private string? LookOf(string path) => _files.GetOrAdd(path, static path =>
        FileStamp.Of(path) is var stamp && stamp != default && stamp.Modified < Started
            ? $"{path} {stamp.Modified.Ticks} {stamp.Length}"
            : null);
}
