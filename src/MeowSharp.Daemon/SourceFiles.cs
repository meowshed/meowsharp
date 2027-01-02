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
    // They can have very many files. C# in there is part of a project only in theory.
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
            || (parent is not null && EntriesOf(parent).Any(e => e is FileInfo && e.Extension.EndsWith("proj", StringComparison.OrdinalIgnoreCase)));
        if (isOutput)
        {
            OutputDirectories[directory] = true;
        }

        return isOutput;
    }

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

        return Under([root], f => f.Extension.ToUpperInvariant() is ".PROPS" or ".TARGETS" or ".PROJITEMS" or ".USER" or ".SLNX" or ".SLN" or ".SLNF");
    }

    /// <summary>The files below directories, except in build output and hidden directories.</summary>
    /// <param name="directories">Where to look, with everything below.</param>
    /// <param name="isWanted">Whether a file counts.</param>
    public static HashSet<string> Under(IEnumerable<string> directories, Predicate<FileInfo> isWanted)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(directories);
        while (pending.TryPop(out var directory))
        {
            if (!visited.Add(directory))
            {
                continue;
            }

            foreach (var entry in EntriesOf(directory))
            {
                if (entry is FileInfo file)
                {
                    if (isWanted(file))
                    {
                        found.Add(file.FullName);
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

    /// <summary>What a directory has. Nothing in one that can't be read or is gone, which a build can't read either.</summary>
    public static IReadOnlyList<FileSystemInfo> EntriesOf(string directory)
    {
        try
        {
            return [.. new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true })];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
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
