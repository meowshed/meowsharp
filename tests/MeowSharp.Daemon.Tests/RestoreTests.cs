// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Tests;

public sealed class RestoreTests
{
    private const string Restored = """
        {"project":{"frameworks":{"net11.0":{"dependencies":{"One":{}}},"net10.0":{"dependencies":{"Two":{}}}}},
         "logs":[{"code":"NU1603","level":"Warning","message":"Found another."},{"level":"Error"}]}
        """;

    [Theory]
    [InlineData("<PackageReference Include=\"One\" /><PackageReference Include=\"two\" />", null)]
    [InlineData("<PackageReference Include=\"One; Three\" />", "Three")]
    [InlineData("<PackageReference Include=\"$(Any)\" /><PackageReference Update=\"Three\" />", null)]
    [InlineData("<PackageReference Include=\"Three\" Condition=\"false\" />", null)]
    public void Packages_that_the_restore_did_not_bring_are_named(string items, string? missing)
    {
        using var code = new TestCode();
        var project = code.Write("App.csproj", $"<Project><ItemGroup>{items}</ItemGroup></Project>");

        var problem = RestoredPackages.FindProblem(project, code.Write("assets.json", Restored));

        Assert.Equal(missing is null ? null : $"These packages are not restored: {missing}. Run `dotnet restore`.", problem);
    }

    [Fact]
    public void A_choice_in_the_project_is_left_to_MSBuild()
    {
        using var code = new TestCode();
        var project = code.Write(
            "App.csproj",
            "<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"><Choose><When Condition=\"false\"><ItemGroup><PackageReference Include=\"Three\" /></ItemGroup></When></Choose></Project>");

        Assert.Null(RestoredPackages.FindProblem(project, code.Write("assets.json", Restored)));
    }

    [Fact]
    public void Half_a_result_of_a_restore_is_a_problem_and_has_no_messages()
    {
        using var code = new TestCode();
        var assets = code.Write("assets.json", Restored[..30]);

        Assert.EndsWith("can't be read. Run `dotnet restore`.", RestoredPackages.FindProblem(code.PathOf("App.csproj"), assets), StringComparison.Ordinal);
        Assert.Empty(RestoreMessage.Read("App", assets));
    }

    [Fact]
    public void Messages_of_the_restore_keep_their_level()
    {
        using var code = new TestCode();

        var messages = RestoreMessage.Read("App", code.Write("assets.json", Restored)).ToList();

        Assert.Equal([true, false], messages.Select(m => m.IsWarning));
        Assert.Equal("NuGet: App: Warning NU1603: Found another.", messages[0].ToString());
    }
}
