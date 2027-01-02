// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon;

/// <summary>No solution or project, or more than one, fits the path a client gave.</summary>
internal sealed class SolutionNotFoundException(string message) : Exception(message);

/// <summary>Finds the solution or project file that a path means.</summary>
internal static class SolutionLocator
{
    private static readonly string[] SolutionEndings = [".slnx", ".sln", ".slnf"];

    /// <summary>
    /// A file stands for itself. For a directory, this is the solution in the nearest directory at or above it that
    /// has one, and otherwise the nearest project.
    /// </summary>
    public static string Find(string path)
    {
        if (File.Exists(path))
        {
            return Path.GetExtension(path).ToLowerInvariant() is ".slnx" or ".sln" or ".slnf" or ".csproj"
                ? path
                : throw new SolutionNotFoundException($"{path} is not a solution or a C# project.");
        }

        if (!Directory.Exists(path))
        {
            throw new SolutionNotFoundException($"{path} does not exist.");
        }

        return Nearest(path, SolutionEndings)
            ?? Nearest(path, [".csproj"])
            ?? throw new SolutionNotFoundException($"No solution or C# project in {path} or above it. Pass the path of one.");
    }

    private static string? Nearest(string path, string[] endings)
    {
        for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
        {
            // The first ending with a match wins, so a solution goes before a filter of it. A directory on the way up can
            // be closed for this user.
            var all = SourceFiles.EntriesOf(directory.FullName).OfType<FileInfo>().ToLookup(f => f.Extension, StringComparer.OrdinalIgnoreCase);
            foreach (var ending in endings)
            {
                var files = all[ending].ToList();
                if (files.Count > 1)
                {
                    var names = string.Join(", ", files.Select(f => f.Name).Order(StringComparer.Ordinal));
                    throw new SolutionNotFoundException($"{directory.FullName} has several: {names}. Pass the path of one.");
                }

                if (files is [var file])
                {
                    return file.FullName;
                }
            }
        }

        return null;
    }
}
