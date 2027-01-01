// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text.Json;

namespace MeowSharp.Setup;

internal enum SkillState
{
    Missing,

    /// <summary>It is the one of this build.</summary>
    Current,

    /// <summary>Another build installed it, and nobody changed it.</summary>
    Old,

    /// <summary>Somebody changed it, or `install` didn't make it.</summary>
    Changed,
}

/// <summary>The skill in the directory of an agent. A list of hashes beside it shows whether somebody changed it.</summary>
/// <param name="skills">The directory in which the agent looks for skills.</param>
/// <param name="source">The skill to install.</param>
internal sealed class InstalledSkill(string skills, string source)
{
    private const string HashesFile = ".installed.json";

    public static string OfThisBuild { get; } = Path.Combine(AppContext.BaseDirectory, "skills", "meowsharp");

    public string Directory { get; } = Path.Combine(skills, "meowsharp");

    /// <summary>Whether `install` made it.</summary>
    public bool IsInstalled => !IsLink(Directory) && File.Exists(Path.Combine(Directory, HashesFile));

    public SkillState State
    {
        get
        {
            // `install` makes no links, also none to the same skill.
            if (IsLink(Directory))
            {
                return SkillState.Changed;
            }

            if (!System.IO.Directory.Exists(Directory))
            {
                return SkillState.Missing;
            }

            var found = Hash(Directory);
            return AreSame(found, Hash(source)) ? SkillState.Current
                : IsInstalled && AreSame(found, Hashes()) ? SkillState.Old
                : SkillState.Changed;
        }
    }

    /// <summary>Writes the skill of this build over what is there.</summary>
    public void Write()
    {
        // Agents look at every directory in there, but not at hidden ones.
        var made = Path.Combine(skills, $".meowsharp-{Guid.NewGuid():N}");
        try
        {
            foreach (var file in Files(source))
            {
                var target = Path.Combine(made, file);
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(source, file), target);
            }

            File.WriteAllText(Path.Combine(made, HashesFile), JsonSerializer.Serialize(Hash(source)));
            Remove();
            System.IO.Directory.Move(made, Directory);
        }
        finally
        {
            Delete(made);
        }
    }

    public void Remove() => Delete(Directory);

    private static void Delete(string directory)
    {
        if (IsLink(directory))
        {
            // What it leads to belongs to somebody else.
            File.Delete(directory);
        }
        else if (System.IO.Directory.Exists(directory))
        {
            System.IO.Directory.Delete(directory, recursive: true);
        }
    }

    private static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;

    private static IEnumerable<string> Files(string directory) =>
        System.IO.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(directory, f).Replace('\\', '/'))
            .Where(f => f != HashesFile && Path.GetFileName(f) != ".DS_Store");

    private static Dictionary<string, string> Hash(string directory) =>
        Files(directory).ToDictionary(f => f, f => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, f)))));

    private static bool AreSame(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(f => b.TryGetValue(f.Key, out var hash) && hash == f.Value);

    private Dictionary<string, string> Hashes()
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Directory, HashesFile))) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
