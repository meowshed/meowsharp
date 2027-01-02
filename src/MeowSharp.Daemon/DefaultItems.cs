// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon;

/// <summary>
/// Adds and removes files of a loaded solution without asking MSBuild, where the answer is certain: in projects that
/// take every C# file below their directory, as the SDK does by default.
/// </summary>
internal static partial class DefaultItems
{
    /// <summary>The solution with the files added and removed, or null when only MSBuild can tell.</summary>
    /// <param name="solution">The loaded solution.</param>
    /// <param name="old">The C# files below the directories of its projects when it was loaded.</param>
    /// <param name="current">Those that exist now.</param>
    public static Solution? Update(Solution solution, IReadOnlySet<string> old, IReadOnlySet<string> current)
    {
        var added = current.Except(old).ToList();
        var removed = old.Except(current).ToList();
        var changed = solution;
        var owners = new HashSet<string>(StringComparer.Ordinal);
        foreach (var project in solution.Projects)
        {
            if (project.FilePath is not { } file || Path.GetDirectoryName(file) is not { } home)
            {
                return null;
            }

            var mine = added.Where(f => IsBelow(home, f)).ToList();
            var gone = removed.Where(f => IsBelow(home, f)).ToList();
            var rules = RulesOf(file);
            if (mine.Count == 0 && gone.Count == 0)
            {
                // It can still take files from elsewhere. One that it names in full is loaded even when it is missing.
                if (rules.Any(OpenInclude().IsMatch) || removed.Any(f => Has(project, f)))
                {
                    return null;
                }

                continue;
            }

            if (rules.Count > 0 || !TakesEverything(project, file, home, old))
            {
                return null;
            }

            owners.Add(file);
            foreach (var id in gone.SelectMany(f => solution.GetDocumentIdsWithFilePath(f)).Where(id => id.ProjectId == project.Id))
            {
                changed = changed.RemoveDocument(id);
            }

            foreach (var path in mine)
            {
                var folders = Path.GetRelativePath(home, path).Split(Path.DirectorySeparatorChar)[..^1];
                changed = changed.AddDocument(DocumentId.CreateNewId(project.Id), Path.GetFileName(path), "", folders, path);
            }
        }

        return owners.Count > 0 ? changed : null;
    }

    private static bool Has(Project project, string file) =>
        project.Solution.GetDocumentIdsWithFilePath(file).Any(id => id.ProjectId == project.Id);

    // What the project and the shared files above it say about C# files. Imports with other names aren't read, which is
    // why the files loaded before have to fit as well.
    private static List<string> RulesOf(string project) => [.. TextsOf(project).SelectMany(f => Rule().Matches(f.Text).Select(m => m.Value))];

    /// <summary>A project file and the shared files above it that say what the project consists of.</summary>
    public static IEnumerable<(string File, string Text)> TextsOf(string project) =>
        SourceFiles.SharedInputsAbove(Path.GetDirectoryName(project)!).Append(project)
            .Where(f => f.EndsWith("proj", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
                || f.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
            .Where(File.Exists)
            .Select(f => (f, File.ReadAllText(f)));

    private static bool TakesEverything(Project project, string file, string home, IReadOnlySet<string> existing)
    {
        // Without an SDK, a project takes only the files it names.
        if (project.Language != LanguageNames.CSharp || !File.ReadAllText(file).Contains("Sdk", StringComparison.Ordinal))
        {
            return false;
        }

        var loaded = project.Documents.Select(d => d.FilePath).OfType<string>().Where(f => IsBelow(home, f) && existing.Contains(f)).ToHashSet();
        return loaded.SetEquals(existing.Where(f => IsBelow(home, f)));
    }

    private static bool IsBelow(string directory, string file) =>
        file.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    [GeneratedRegex(@"<Compile\b[^>]*>|EnableDefault(Compile)?Items|DefaultItemExcludes\w*|DefaultExcludesInProjectFolder", RegexOptions.IgnoreCase)]
    private static partial Regex Rule();

    [GeneratedRegex("""\bInclude\s*=\s*["'][^"']*[*$@]""", RegexOptions.IgnoreCase)]
    private static partial Regex OpenInclude();
}
