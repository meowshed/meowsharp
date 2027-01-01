// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Setup;

namespace MeowSharp.Tests;

public sealed class InstalledSkillTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("meowsharp-").FullName;

    public InstalledSkillTests()
    {
        Write("source/SKILL.md", "one");
        Write("source/references/more.md", "more");
        Skill = new InstalledSkill(Path.Combine(_root, "skills"), Path.Combine(_root, "source"));
    }

    private InstalledSkill Skill { get; }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void It_knows_an_old_copy_from_a_changed_one()
    {
        Assert.Equal(SkillState.Missing, Skill.State);
        Skill.Write();
        Assert.Equal(SkillState.Current, Skill.State);
        Write("source/SKILL.md", "two");
        Assert.Equal(SkillState.Old, Skill.State);
        Write("skills/meowsharp/SKILL.md", "mine");
        Assert.Equal(SkillState.Changed, Skill.State);

        Skill.Write();

        Assert.Equal(SkillState.Current, Skill.State);
        Assert.Equal(["meowsharp"], Directory.GetFileSystemEntries(Path.Combine(_root, "skills")).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("source")]
    [InlineData("nowhere")]
    public void A_link_belongs_to_the_user_and_its_target_stays(string target)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need special rights.");
        Directory.CreateDirectory(Path.Combine(_root, "skills"));
        Directory.CreateSymbolicLink(Skill.Directory, Path.Combine(_root, target));

        Assert.Equal(SkillState.Changed, Skill.State);
        Assert.False(Skill.IsInstalled);
        Skill.Write();

        Assert.Equal(SkillState.Current, Skill.State);
        Assert.True(Skill.IsInstalled);
        Assert.Equal("one", File.ReadAllText(Path.Combine(_root, "source", "SKILL.md")));
        Assert.Equal(["meowsharp"], Directory.GetFileSystemEntries(Path.Combine(_root, "skills")).Select(Path.GetFileName));
    }

    private void Write(string file, string text)
    {
        var path = Path.Combine(_root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
