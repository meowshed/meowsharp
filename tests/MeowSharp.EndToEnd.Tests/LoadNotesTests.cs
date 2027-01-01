// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon;

namespace MeowSharp.EndToEnd.Tests;

public sealed class LoadNotesTests
{
    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>
        """;

    [Fact]
    public async Task A_project_that_the_build_leaves_out_is_named_once_and_not_checked()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("All.slnx", """
            <Solution>
              <Project Path="App/App.csproj" />
              <Project Path="Broken/Broken.csproj"><Build Project="false" /></Project>
            </Solution>
            """);
        sandbox.Write("Broken/Broken.csproj", Project);
        sandbox.Write("Broken/Broken.cs", "class Broken : Missing;");
        await sandbox.ExpectAsync("dotnet", "restore", "App");

        var first = await sandbox.RunCodeAsync("(await DiagnosticsAsync()).Length");
        var second = await sandbox.RunCodeAsync("(await DiagnosticsAsync()).Length");
        var asked = await sandbox.RunCodeAsync("""(await DiagnosticsAsync(Solution.Projects.Single(p => p.Name == "Broken"))).Length > 0""");
        var status = await sandbox.StatusAsync();

        Assert.Equal("0", first.Output.Trim());
        Assert.StartsWith("NOT BUILT: the solution leaves these projects out of its build: Broken.", first.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("INCOMPLETE", first.Error, StringComparison.Ordinal);
        Assert.Equal("0", second.Output.Trim());
        Assert.Empty(second.Error);
        Assert.Equal("True", asked.Output.Trim());
        Assert.Contains("NOT BUILT: ", status.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_additional_file_that_a_project_lists_twice_leaves_nothing_out()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("App/Notes.md", "Text");
        sandbox.Write("Directory.Build.targets", """
            <Project><ItemGroup><AdditionalFiles Include="Notes.md" /><AdditionalFiles Include="Notes.md" /></ItemGroup></Project>
            """);
        await sandbox.ExpectAsync("dotnet", "restore", "App");

        var answer = await sandbox.RunCodeAsync("Solution.Projects.Single().AdditionalDocuments.Any(d => d.Name == \"Notes.md\")");

        Assert.Equal("True", answer.Output.Trim());
        Assert.Empty(answer.Error);
    }

    [Fact]
    public async Task The_same_problem_of_many_projects_is_one_line_and_stays_in_every_answer()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("All.slnx", """
            <Solution><Project Path="App/App.csproj" /><Project Path="Other/Other.csproj" /><Project Path="Third/Third.csproj" /></Solution>
            """);
        sandbox.Write("Other/Other.csproj", Project);
        sandbox.Write("Third/Third.csproj", Project);

        var first = await sandbox.RunCodeAsync("1");
        var second = await sandbox.RunCodeAsync("2");

        var note = Assert.Single(Notes(first), n => n.Contains("dotnet restore", StringComparison.Ordinal));
        Assert.Contains("App, Other, Third", note, StringComparison.Ordinal);
        Assert.StartsWith("INCOMPLETE, as said in full before: ", Assert.Single(Notes(second)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("All.slnx")]
    [InlineData("Old.sln")]
    [InlineData("Some.slnf")]
    public async Task Every_kind_of_solution_says_what_its_build_leaves_out(string file)
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("All.slnx", """
            <Solution>
              <Project Path="App/App.csproj" />
              <Project Path="Broken/Broken.csproj"><Build Solution="Debug|*" Project="false" /></Project>
              <Project Path="Debug/Debug.csproj"><Build Solution="Release|*" Project="false" /></Project>
            </Solution>
            """);
        sandbox.Write("Some.slnf", """
            { "solution": { "path": "All.slnx", "projects": ["App\\App.csproj", "Broken\\Broken.csproj"] } }
            """);
        sandbox.Write("Old.sln", """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "App", "App\App.csproj", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Broken", "Broken\Broken.csproj", "{21111111-1111-1111-1111-111111111111}"
            EndProject
            Global
                GlobalSection(SolutionConfigurationPlatforms) = preSolution
                    Debug|Any CPU = Debug|Any CPU
                EndGlobalSection
                GlobalSection(ProjectConfigurationPlatforms) = postSolution
                    {11111111-1111-1111-1111-111111111111}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
                    {11111111-1111-1111-1111-111111111111}.Debug|Any CPU.Build.0 = Debug|Any CPU
                    {21111111-1111-1111-1111-111111111111}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
                EndGlobalSection
            EndGlobal
            """);

        var excluded = await SolutionBuild.FindExcludedAsync(
            Path.Combine(sandbox.Root, file), TestContext.Current.CancellationToken);

        Assert.Equal([Path.Combine(sandbox.Root, "Broken", "Broken.csproj")], excluded);
    }

    private static string[] Notes(Outcome outcome) => outcome.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}
