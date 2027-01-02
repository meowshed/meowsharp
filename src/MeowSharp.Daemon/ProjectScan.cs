// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon;

/// <summary>Lists the files whose coming and going can change what the projects of a solution consist of.</summary>
/// <remarks>
/// Only MSBuild knows which files a project takes. This list tells when to ask it again, so a file too many costs a
/// load, and one that is missing here would stay unnoticed.
/// </remarks>
internal sealed partial class ProjectScan
{
    private readonly IReadOnlyCollection<string> _roots;
    private readonly IReadOnlyCollection<string> _single;
    private readonly HashSet<string> _extensions = new(StringComparer.OrdinalIgnoreCase) { ".editorconfig", ".globalconfig" };

    public ProjectScan(Solution solution)
    {
        var homes = solution.Projects.Select(p => Path.GetDirectoryName(p.FilePath)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var roots = new HashSet<string>(homes, StringComparer.Ordinal);
        foreach (var project in solution.Projects.Where(p => p.FilePath is not null).DistinctBy(p => p.FilePath))
        {
            var additional = project.AdditionalDocuments.Select(d => Path.GetExtension(d.FilePath ?? d.Name)).Where(e => e.Length > 0);
            foreach (var (file, text) in DefaultItems.TextsOf(project.FilePath!))
            {
                if (RazorSdk().IsMatch(text))
                {
                    _extensions.UnionWith([".razor", ".cshtml"]);
                }

                foreach (Match include in OpenInclude().Matches(text))
                {
                    var pattern = include.Groups["pattern"].Value.Trim();
                    roots.UnionWith(RootOf(pattern, file, project.FilePath!) is { } root ? [root] : []);
                    if (!include.Groups["item"].Value.Equals("Compile", StringComparison.OrdinalIgnoreCase))
                    {
                        _extensions.UnionWith(Path.GetExtension(pattern) is { Length: > 1 } only && !only.Contains('*', StringComparison.Ordinal) ? [only] : additional);
                    }
                }
            }
        }

        // An import can have a pattern that isn't seen here. Its files are then at least in the same directories.
        _roots = roots;
        _single = [.. solution.Projects.SelectMany(p => p.Documents).Select(d => d.FilePath).OfType<string>()
            .Where(f => !SourceFiles.IsBuildOutput(f)).Select(f => Path.GetDirectoryName(f)!).Distinct()
            .Where(d => !roots.Any(r => d == r || d.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.Ordinal)))];
    }

    /// <summary>The C# files that there are, and the other files, such as settings of analyzers.</summary>
    public (HashSet<string> Sources, HashSet<string> Others) List()
    {
        var found = SourceFiles.Under(_roots, IsWanted);
        found.UnionWith(_single.SelectMany(SourceFiles.EntriesOf).OfType<FileInfo>().Where(f => IsWanted(f)).Select(f => f.FullName));
        var others = found.Where(f => !IsSource(f)).ToHashSet(StringComparer.Ordinal);
        found.ExceptWith(others);
        return (found, others);
    }

    public static bool IsSource(string file) => Path.GetExtension(file).Equals(".cs", StringComparison.OrdinalIgnoreCase);

    private bool IsWanted(FileInfo file) => IsSource(file.Name) || _extensions.Contains(file.Extension);

    /// <summary>The directory in which a pattern starts to look, or null when a property decides that.</summary>
    private static string? RootOf(string pattern, string file, string project)
    {
        var (here, home) = (Path.GetDirectoryName(file)!, Path.GetDirectoryName(project)!);
        pattern = pattern
            .Replace("$(MSBuildThisFileDirectory)", here + "/", StringComparison.OrdinalIgnoreCase)
            .Replace("$(MSBuildProjectDirectory)", home, StringComparison.OrdinalIgnoreCase)
            .Replace('\\', '/');
        var start = pattern[..pattern.IndexOfAny(['*', '?'])];
        return start.Contains("$(", StringComparison.Ordinal) || start.Contains(';', StringComparison.Ordinal)
            ? null
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(start[..(start.LastIndexOf('/') + 1)], home));
    }

    [GeneratedRegex("""<(?<item>Compile|AdditionalFiles)\b[^>]*?\bInclude\s*=\s*["'](?<pattern>[^"']*[*?][^"']*)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex OpenInclude();

    [GeneratedRegex(@"Microsoft\.NET\.Sdk\.(Web|Razor|BlazorWebAssembly)", RegexOptions.IgnoreCase)]
    private static partial Regex RazorSdk();
}
