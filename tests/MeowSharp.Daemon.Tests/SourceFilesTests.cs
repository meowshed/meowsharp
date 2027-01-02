// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Tests;

public sealed class SourceFilesTests
{
    [Fact]
    public void Build_output_is_what_lies_next_to_a_project_or_in_artifacts()
    {
        using var code = new TestCode(("obj/a.cs", ""), ("bin/a.cs", ""), ("Models/Obj/a.cs", ""), ("Reports/Artifacts/a.cs", ""), ("artifacts/obj/App/a.cs", ""));

        var found = SourceFiles.Under([code.Root], f => f.Extension == ".cs").Select(f => Path.GetRelativePath(code.Root, f).Replace('\\', '/'));

        Assert.Equal(["Models/Obj/a.cs", "Reports/Artifacts/a.cs"], found.Order(StringComparer.Ordinal));
        Assert.True(SourceFiles.IsBuildOutput(code.PathOf("obj/a.cs")));
        Assert.True(SourceFiles.IsBuildOutput(code.PathOf("artifacts/obj/App/a.cs")));
        Assert.False(SourceFiles.IsBuildOutput(code.PathOf("Models/Obj/a.cs")));
        Assert.False(SourceFiles.IsBuildOutput(code.PathOf("objects/a.cs")));
        Assert.False(SourceFiles.IsBuildOutput(code.PathOf("obj")));
    }

    [Fact]
    public void The_stamp_of_a_link_changes_with_its_target()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need special rights.");
        using var code = new TestCode(("a.cs", "a"));
        File.CreateSymbolicLink(code.PathOf("link.cs"), "a.cs");
        var before = FileStamp.Of(code.PathOf("link.cs"));

        code.Write("a.cs", "longer");

        Assert.NotEqual(before, FileStamp.Of(code.PathOf("link.cs")));
        Assert.Equal(FileStamp.Of(code.PathOf("a.cs")), FileStamp.Of(code.PathOf("link.cs")));
    }
}
