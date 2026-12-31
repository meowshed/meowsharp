// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Changes;

/// <summary>Writes changes to several files: all of them or none.</summary>
/// <remarks>
/// The new content first goes to a temporary file next to each target. Only when all are there and every target still
/// has its old content do they take their places. If that fails halfway, the old contents come back. Only an end of the
/// process in that moment can leave a part.
/// </remarks>
internal static class FileWriter
{
    /// <summary>Writes the changes.</summary>
    /// <exception cref="IOException">Nothing was written. The message says why.</exception>
    public static void Write(IReadOnlyList<FileChange> changes)
    {
        // A link stays a link: its target is written.
        var files = changes.Select(c => (Change: c, Target: Resolve(c.Path))).ToList();
        var temporary = new Dictionary<string, string>();
        var done = new List<(string Target, byte[]? Old)>();
        try
        {
            foreach (var (change, target) in files.Where(f => f.Change.After is not null))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var file = $"{target}.{Guid.NewGuid():N}.meowsharp-tmp";
                temporary[target] = file;
                File.WriteAllBytes(file, FileChange.Bytes(change.After!));
                if (!OperatingSystem.IsWindows() && File.Exists(target))
                {
                    File.SetUnixFileMode(file, File.GetUnixFileMode(target));
                }
            }

            foreach (var (change, target) in files)
            {
                CheckUnchanged(change, target);
            }

            foreach (var (change, target) in files)
            {
                done.Add((target, change.Before is null ? null : File.ReadAllBytes(target)));
                if (temporary.TryGetValue(target, out var file))
                {
                    File.Move(file, target, overwrite: change.Before is not null);
                }
                else
                {
                    File.Delete(target);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Restore(done);
            throw new IOException($"Nothing was written. {e.Message}", e);
        }
        finally
        {
            foreach (var file in temporary.Values)
            {
                File.Delete(file);
            }
        }
    }

    private static string Resolve(string path) =>
        File.Exists(path) ? File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path : path;

    private static void CheckUnchanged(FileChange change, string target)
    {
        if (change.Before is null)
        {
            if (File.Exists(target))
            {
                throw new IOException($"{change.Path} already exists.");
            }
        }
        else if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(FileChange.Bytes(change.Before)))
        {
            // The same check finds a file that isn't UTF-8: its text can't be turned back into its bytes.
            throw new IOException(
                $"{change.Path} isn't what the change was made from: it changed on disk, or it isn't UTF-8. Start again from Solution.");
        }
    }

    private static void Restore(List<(string Target, byte[]? Old)> done)
    {
        foreach (var (target, old) in done)
        {
            if (old is null)
            {
                File.Delete(target);
            }
            else if (!File.Exists(target) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(old))
            {
                File.WriteAllBytes(target, old);
            }
        }
    }
}
