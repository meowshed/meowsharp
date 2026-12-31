// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class ApplyConflictTests : ChangeTestBase
{
    [Fact]
    public async Task A_file_that_changed_meanwhile_stops_the_whole_change()
    {
        await using var sandbox = await CreateAsync();
        sandbox.Write("App/Other.cs", "class Other;");
        await RunAsync(sandbox, """
            var changed = await Edit(await Edit(Solution, "First.cs", "First", "Renamed"), "Other.cs", "Other", "Changed");
            """);
        sandbox.Write("App/Other.cs", "class Other; // by hand");
        await RunAsync(sandbox, "Solution.Id");

        var refused = await sandbox.RunCodeAsync("await ApplyAsync(changed)");

        Assert.Equal(1, refused.ExitCode);
        Assert.Contains("Nothing was written", refused.Error, StringComparison.Ordinal);
        Assert.Equal("class First;", sandbox.Read("App/First.cs"));
        Assert.Equal("class Other; // by hand", sandbox.Read("App/Other.cs"));
        Assert.Empty(Directory.GetFiles(sandbox.Root, "*.meowsharp-tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_change_leaves_files_alone_that_others_edited_since()
    {
        await using var sandbox = await CreateAsync();
        sandbox.Write("App/Other.cs", "class Other;");
        await RunAsync(sandbox, "var changed = await Edit(Solution, \"First.cs\", \"First\", \"Renamed\");");
        sandbox.Write("App/Other.cs", "class Other; // by hand");

        await RunAsync(sandbox, "await ApplyAsync(changed)");

        Assert.Equal("class Renamed;", sandbox.Read("App/First.cs"));
        Assert.Equal("class Other; // by hand", sandbox.Read("App/Other.cs"));
    }
}
