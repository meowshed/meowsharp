// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Changes;

/// <summary>Writes changes to several files: all of them or none.</summary>
/// <remarks>
/// The new content first goes to a temporary file next to each target. Then one file after another is compared with its
/// old content, copied, and replaced. When one of them fails, the copies take their places again. Only an end of the
/// process in that moment can leave a part.
/// </remarks>
internal static class FileWriter
{
    private const string Extension = ".meowsharp-tmp";

    /// <summary>Writes the changes.</summary>
    /// <param name="changes">The changes, one for each path.</param>
    /// <param name="onReplace">Is called before each file is compared and replaced. A test can interfere there.</param>
    /// <exception cref="IOException">
    /// Nothing was written, or the message names the files that couldn't be brought back.
    /// </exception>
    public static void Write(IReadOnlyList<FileChange> changes, Action<string>? onReplace = null)
    {
        var steps = new List<Step>();
        var done = new Stack<Step>();
        try
        {
            steps.AddRange(Plan(changes));
            foreach (var step in steps.Where(s => s.Change.After is not null))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(step.Target)!);
                File.WriteAllBytes(step.New, FileChange.Bytes(step.Change.After!));
                if (!OperatingSystem.IsWindows() && File.Exists(step.Target))
                {
                    File.SetUnixFileMode(step.New, File.GetUnixFileMode(step.Target));
                }
            }

            // Most conflicts show here, before any file has changed.
            var deleted = steps.Where(s => s.Change.After is null).Select(s => s.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var step in steps.Where(s => s.Change.Before is not null || !deleted.Contains(s.Target)))
            {
                CheckUnchanged(step);
            }

            // Deletions come first: on many disks, a file with another case in its name is the same file.
            foreach (var step in steps.OrderBy(s => s.Change.After is not null))
            {
                onReplace?.Invoke(step.Target);
                Replace(step);
                done.Push(step);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw Undo(done) is { Count: > 0 } lost
                ? new IOException($"{e.Message} These files couldn't be brought back to what they were:{string.Concat(lost)}", e)
                : new IOException($"Nothing was written. {e.Message}", e);
        }
        finally
        {
            foreach (var step in steps)
            {
                Discard(step.New);
                Discard(step.IsLost ? null : step.Old);
            }
        }
    }

    /// <summary>What to do with each file on disk. Several paths can lead to one file.</summary>
    private static IEnumerable<Step> Plan(IReadOnlyList<FileChange> changes)
    {
        // A link stays a link when its target gets new content. To delete it doesn't delete the target.
        foreach (var same in changes.GroupBy(c => c.After is null ? c.Path : Resolve(c.Path)))
        {
            if (same.DistinctBy(c => c.After?.ToString()).Count() > 1)
            {
                throw new IOException($"{string.Join(" and ", same.Select(c => c.Path))} are the same file and were changed differently.");
            }

            yield return new Step(same.First(), same.Key);
        }
    }

    private static string Resolve(string path) =>
        File.Exists(path) ? File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path : path;

    private static void Replace(Step step)
    {
        CheckUnchanged(step);
        if (step.Change.Before is not null)
        {
            if (new FileInfo(step.Target).LinkTarget is { } link)
            {
                File.CreateSymbolicLink(step.Old, link);
            }
            else
            {
                File.Copy(step.Target, step.Old);
            }
        }

        if (step.Change.After is null)
        {
            File.Delete(step.Target);
        }
        else
        {
            File.Move(step.New, step.Target, overwrite: step.Change.Before is not null);
        }
    }

    private static void CheckUnchanged(Step step)
    {
        if (step.Change.Before is null)
        {
            if (Path.Exists(step.Target))
            {
                throw new IOException($"{step.Change.Path} already exists.");
            }
        }
        else if (!File.Exists(step.Target) || !File.ReadAllBytes(step.Target).AsSpan().SequenceEqual(FileChange.Bytes(step.Change.Before)))
        {
            // The same check finds a file that isn't UTF-8: its text can't be turned back into its bytes.
            throw new IOException(
                $"{step.Change.Path} isn't what the change was made from: it changed on disk, or it isn't UTF-8. Start again from Solution.");
        }
    }

    /// <summary>Brings the old files back.</summary>
    /// <returns>A line for each file for which that failed.</returns>
    private static List<string> Undo(Stack<Step> done)
    {
        var lost = new List<string>();
        foreach (var step in done)
        {
            try
            {
                if (step.Change.Before is null)
                {
                    File.Delete(step.Target);
                }
                else
                {
                    File.Move(step.Old, step.Target, overwrite: true);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                step.IsLost = true;
                lost.Add($"\n  {step.Target}{(step.Change.Before is null ? "" : $", whose old content is in {step.Old}")}");
            }
        }

        return lost;
    }

    // What is left over does no harm, and the answer about the write matters more.
    private static void Discard(string? file)
    {
        try
        {
            if (file is not null)
            {
                File.Delete(file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class Step(FileChange change, string target)
    {
        private readonly string _unique = $"{target}.{Guid.NewGuid():N}";

        public FileChange Change => change;

        /// <summary>The file on disk.</summary>
        public string Target => target;

        /// <summary>Where the new content waits.</summary>
        public string New => _unique + Extension;

        /// <summary>Where the old file is kept until all is done.</summary>
        public string Old => _unique + ".old" + Extension;

        /// <summary>Whether the old file couldn't be brought back, so that its copy has to stay.</summary>
        public bool IsLost { get; set; }
    }
}
