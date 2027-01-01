// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon;

/// <summary>What a file looked like when it was last read.</summary>
internal readonly record struct FileStamp(DateTime Modified, long Length)
{
    /// <summary>The stamp of a file that doesn't exist is the default value.</summary>
    public static FileStamp Of(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new FileStamp(file.LastWriteTimeUtc, file.Length) : default;
    }
}

/// <summary>Finds the files on disk that decide what a solution consists of.</summary>
internal static class SourceFiles
{
    private static readonly HashSet<string> SkippedDirectories =
        new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "artifacts", "node_modules", "TestResults" };

    // Files that take part in evaluating a project from any directory above it.
    private static readonly string[] SharedInputs =
    [
        "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json", "nuget.config",
        "NuGet.Config", ".editorconfig", ".globalconfig",
    ];

    public static bool IsBuildOutput(string? path) =>
        path is not null && path.Split('/', '\\').Any(part => part.Equals("obj", StringComparison.OrdinalIgnoreCase));

    /// <summary>Every C# file under the directories, except in build output and hidden directories.</summary>
    /// <remarks>
    /// The project file decides which of them it compiles. This set only tells when to ask it again, so a file too
    /// many costs a reload and never a wrong answer.
    /// </remarks>
    public static HashSet<string> CSharpUnder(IEnumerable<string> directories) => Under(directories, [".cs"]);

    /// <summary>Every file that MSBuild can import, in the repository of a path or else in its directory.</summary>
    public static HashSet<string> ImportsAround(string path)
    {
        var home = Path.GetDirectoryName(path)!;
        var root = home;
        for (var current = home; current is not null; current = Path.GetDirectoryName(current))
        {
            if (Path.Exists(Path.Combine(current, ".git")))
            {
                root = current;
                break;
            }
        }

        return Under([root], [".props", ".targets", ".projitems", ".user", ".slnx", ".sln", ".slnf"]);
    }

    private static HashSet<string> Under(IEnumerable<string> directories, string[] extensions)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(directories);
        while (pending.TryPop(out var directory))
        {
            if (!visited.Add(directory) || !Directory.Exists(directory))
            {
                continue;
            }

            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (entry is FileInfo)
                {
                    if (extensions.Contains(entry.Extension, StringComparer.OrdinalIgnoreCase))
                    {
                        found.Add(entry.FullName);
                    }
                }
                else if (entry.Name[0] != '.' && !SkippedDirectories.Contains(entry.Name) && entry.LinkTarget is null)
                {
                    pending.Push(entry.FullName);
                }
            }
        }

        return found;
    }

    /// <summary>The places at or above a directory where a file would change how its projects are evaluated.</summary>
    public static IEnumerable<string> SharedInputsAbove(string directory)
    {
        for (var current = directory; current is not null; current = Path.GetDirectoryName(current))
        {
            foreach (var name in SharedInputs)
            {
                yield return Path.Combine(current, name);
            }
        }
    }
}
