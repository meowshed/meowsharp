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
internal sealed class InstalledSkill(string skills)
{
    private const string HashesFile = ".installed.json";

    private static readonly string Source = Path.Combine(AppContext.BaseDirectory, "skills", "meowsharp");

    public string Directory { get; } = Path.Combine(skills, "meowsharp");

    /// <summary>Whether `install` made it.</summary>
    public bool IsInstalled => File.Exists(Path.Combine(Directory, HashesFile));

    public SkillState State
    {
        get
        {
            if (!System.IO.Directory.Exists(Directory))
            {
                return SkillState.Missing;
            }

            var found = Hash(Directory);
            return AreSame(found, Hash(Source)) ? SkillState.Current
                : IsInstalled && AreSame(found, Hashes()) ? SkillState.Old
                : SkillState.Changed;
        }
    }

    /// <summary>Writes the skill of this build over what is there.</summary>
    public void Write()
    {
        var made = Directory + ".new";
        Delete(made);
        foreach (var file in Files(Source))
        {
            var target = Path.Combine(made, file);
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(Source, file), target);
        }

        File.WriteAllText(Path.Combine(made, HashesFile), JsonSerializer.Serialize(Hash(Source)));
        Remove();
        System.IO.Directory.Move(made, Directory);
    }

    public void Remove() => Delete(Directory);

    private static void Delete(string directory)
    {
        if (System.IO.Directory.Exists(directory))
        {
            System.IO.Directory.Delete(directory, recursive: true);
        }
    }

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
