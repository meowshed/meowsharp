// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class FreshnessTests
{
    [Fact]
    public async Task A_changed_text_is_seen_without_loading_again()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);

        sandbox.Write("App/First.cs", "class First; class Second;");

        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 2);
    }

    [Fact]
    public async Task A_link_to_nothing_does_not_stop_the_work()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need special rights.");
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);

        File.CreateSymbolicLink(Path.Combine(sandbox.Root, "App", "Gone.cs"), "nowhere.cs");

        var answer = await sandbox.RunCodeAsync("(await FindAsync(\"First\")).Name");
        Assert.True(answer.ExitCode == 0, answer.ToString());
    }

    [Fact]
    public async Task Added_and_deleted_files_are_seen_without_loading_again()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);

        sandbox.Write("App/Deep/Second.cs", "class Second; class Third;");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 2, types: 3);

        File.Delete(Path.Combine(sandbox.Root, "App", "First.cs"));
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 2);
    }

    [Theory]
    [InlineData("App/App.csproj", """<ItemGroup><Compile Remove="Old*.cs" /></ItemGroup>""")]
    [InlineData("Directory.Build.targets", """<ItemGroup><Compile Remove="Old*.cs" /></ItemGroup>""")]
    [InlineData("App/App.csproj", """<PropertyGroup><DefaultItemExcludes>$(DefaultItemExcludes);Old*.cs</DefaultItemExcludes></PropertyGroup>""")]
    [InlineData("App/Own.props", """<ItemGroup><Compile Remove="Old*.cs" /></ItemGroup>""")]
    public async Task A_new_file_that_a_rule_leaves_out_stays_out(string file, string rule)
    {
        await using var sandbox = new Sandbox();
        var import = file.EndsWith("Own.props", StringComparison.Ordinal) ? """<Import Project="Own.props" />""" : "";
        sandbox.Write("App/App.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              {import}{(file == "App/App.csproj" ? rule : "")}
            </Project>
            """);
        if (file != "App/App.csproj")
        {
            sandbox.Write(file, $"<Project>{rule}</Project>");
        }

        // An import isn't read, so a file that its rule leaves out has to be there from the start.
        sandbox.Write("App/Old0.cs", "class Old0;");
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);

        sandbox.Write("App/Old1.cs", "class Old1;");

        AssertLoaded(await sandbox.StatusAsync(), loads: 2, files: 1, types: 1);
    }

    [Fact]
    public async Task Rules_of_other_projects_about_their_own_files_cause_no_reload()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("All.slnx", """
            <Solution><Project Path="App/App.csproj" /><Project Path="Other/Other.csproj" /></Solution>
            """);
        sandbox.Write("Other/Other.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              <ItemGroup><Compile Remove="Fixtures/**/*.cs" /><Compile Include="../App/First.cs" Link="First.cs" /></ItemGroup>
            </Project>
            """);
        await sandbox.ExpectAsync("dotnet", "restore", "All.slnx");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);

        sandbox.Write("App/Second.cs", "class Second;");

        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 2, types: 2);
    }

    [Fact]
    public async Task A_new_file_reaches_every_project_that_takes_it()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("All.slnx", """
            <Solution><Project Path="App/App.csproj" /><Project Path="Linked/Linked.csproj" /></Solution>
            """);
        sandbox.Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>net11.0;netstandard2.0</TargetFrameworks></PropertyGroup></Project>
            """);
        sandbox.Write("Linked/Linked.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              <ItemGroup><Compile Include="../App/*.cs" /></ItemGroup>
            </Project>
            """);
        await sandbox.ExpectAsync("dotnet", "restore", "All.slnx");
        const string Count = "Solution.Projects.Sum(p => p.Documents.Count(d => d.Name == \"Second.cs\"))";
        Assert.Equal("0", (await sandbox.RunCodeAsync(Count)).Output.Trim());

        sandbox.Write("App/Second.cs", "class Second;");

        Assert.Equal("3", (await sandbox.RunCodeAsync(Count)).Output.Trim());
    }

    [Fact]
    public async Task A_branch_switch_is_seen()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        sandbox.Write(".gitignore", "obj/");
        await GitAsync(sandbox, "init", "-q", "-b", "main");
        await GitAsync(sandbox, "add", ".");
        await GitAsync(sandbox, "commit", "-qm", "one");
        await GitAsync(sandbox, "switch", "-qc", "other");
        sandbox.Write("App/First.cs", "class First; class Changed;");
        sandbox.Write("App/Second.cs", "class Second;");
        await GitAsync(sandbox, "add", ".");
        await GitAsync(sandbox, "commit", "-qm", "two");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 2, types: 3);

        await GitAsync(sandbox, "switch", "-q", "main");

        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);
    }

    [Fact]
    public async Task A_changed_project_file_is_seen()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        sandbox.Write("Shared/Shared.cs", "class Shared;");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);

        sandbox.Write("Directory.Build.props", """
            <Project><ItemGroup><Compile Include="../Shared/Shared.cs" /></ItemGroup></Project>
            """);

        AssertLoaded(await sandbox.StatusAsync(), loads: 2, files: 2, types: 2);
    }

    [Fact]
    public async Task A_missing_restore_is_reported_until_it_is_done()
    {
        await using var sandbox = new Sandbox();
        Assert.Contains("INCOMPLETE: App: ", (await sandbox.StatusAsync()).Output, StringComparison.Ordinal);

        await sandbox.ExpectAsync("dotnet", "restore", "App");

        AssertLoaded(await sandbox.StatusAsync(), loads: 2, files: 1, types: 1);
    }

    [Fact]
    public async Task A_build_works_while_the_solution_is_loaded_and_causes_no_reload()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "build", "App");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);

        await sandbox.ExpectAsync("dotnet", "build", "App", "--no-incremental");

        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);
    }

    private static Task GitAsync(Sandbox sandbox, params string[] arguments) => sandbox.ExpectAsync(
        "git",
        [
            "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false",
            "-c", "core.hooksPath=.none", .. arguments,
        ]);

    private static void AssertLoaded(Outcome status, int loads, int files, int types)
    {
        Assert.True(status.ExitCode == 0, status.ToString());
        Assert.Contains($", loaded {loads} time(s)", status.Output, StringComparison.Ordinal);
        Assert.Contains($"  App: {files} files, {types} types", status.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("INCOMPLETE", status.Output, StringComparison.Ordinal);
    }
}
