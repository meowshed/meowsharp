// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;

namespace MeowSharp.Daemon;

/// <summary>What a file looked like when it was last read.</summary>
internal readonly record struct FileStamp(DateTime Modified, long Length)
{
    /// <summary>The stamp of a file that doesn't exist is the default value.</summary>
    public static FileStamp Of(string path)
    {
        var file = new FileInfo(path);
        if (file.Exists && file.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            // A link doesn't change when its target does.
            file = file.ResolveLinkTarget(returnFinalTarget: true) as FileInfo ?? file;
        }

        return file.Exists ? new FileStamp(file.LastWriteTimeUtc, file.Length) : default;
    }
}

/// <summary>Finds the files on disk that decide what a solution consists of.</summary>
internal static class SourceFiles
{
    private static readonly HashSet<string> SkippedDirectories =
        new(StringComparer.OrdinalIgnoreCase) { "node_modules", "TestResults" };

    // Files that take part in evaluating a project from any directory above it.
    private static readonly string[] SharedInputs =
    [
        "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json", "nuget.config",
        "NuGet.Config", ".editorconfig", ".globalconfig",
    ];

    private static readonly ConcurrentDictionary<string, bool> OutputDirectories = new(StringComparer.Ordinal);

    /// <summary>Whether a build made the file: it is in the `obj` of a project or of the artifacts of a repository.</summary>
    public static bool IsBuildOutput(string? path)
    {
        for (var end = path?.Length ?? 0; end > 0 && path!.LastIndexOf("obj", end - 1, StringComparison.OrdinalIgnoreCase) is > 0 and var at; end = at)
        {
            if (IsSeparator(path[at - 1]) && at + 3 < path.Length && IsSeparator(path[at + 3]) && IsOutputDirectory(path[..(at + 3)]))
            {
                return true;
            }
        }

        return false;

        static bool IsSeparator(char c) => c is '/' or '\\';
    }

    /// <summary>Whether a directory with the name `bin` or `obj` is for builds and not a part of the source.</summary>
    private static bool IsOutputDirectory(string directory)
    {
        if (OutputDirectories.ContainsKey(directory))
        {
            return true;
        }

        var parent = Path.GetDirectoryName(directory);
        var isOutput = Path.GetFileName(parent) == "artifacts"
            || (Directory.Exists(parent) && Directory.EnumerateFiles(parent, "*.*proj").Any());
        if (isOutput)
        {
            OutputDirectories[directory] = true;
        }

        return isOutput;
    }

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
                else if (entry.Name[0] != '.' && !SkippedDirectories.Contains(entry.Name) && entry.LinkTarget is null
                    && !(entry.Name.ToUpperInvariant() is "BIN" or "OBJ" && IsOutputDirectory(entry.FullName)))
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
