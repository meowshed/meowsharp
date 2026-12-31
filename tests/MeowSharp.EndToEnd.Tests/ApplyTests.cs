// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class ApplyTests : ChangeTestBase
{
    [Fact]
    public async Task Applying_writes_and_the_same_input_goes_on_with_the_new_code()
    {
        await using var sandbox = await CreateAsync();

        await RunAsync(sandbox, """
            await ApplyAsync(await Edit(Solution, "First.cs", "First;", "First; class Second;"));
            await ApplyAsync(await Edit(Solution, "First.cs", "Second;", "Second; class Third;"));
            """);

        Assert.Equal("class First; class Second; class Third;", sandbox.Read("App/First.cs"));
    }

    [Fact]
    public async Task Files_can_be_added_and_deleted()
    {
        await using var sandbox = await CreateAsync();

        var answer = await RunAsync(sandbox, """
            var project = Solution.Projects.First();
            var next = project.AddDocument("New.cs", "class New : Base;\n", ["Deep"]).Project.AddDocument("Base.cs", "class Base;\n").Project;
            Console.WriteLine(await ApplyAsync(next.RemoveDocument(next.Documents.First(d => d.Name == "First.cs").Id).Solution));
            (await DiagnosticsAsync()).Length
            """);

        Assert.StartsWith("3 file(s) differ, written. Diagnostics: 0 new, 0 gone.", answer, StringComparison.Ordinal);
        Assert.EndsWith("\n0\n", answer, StringComparison.Ordinal);
        Assert.Equal("class New : Base;\n", sandbox.Read("App/Deep/New.cs"));
        Assert.False(File.Exists(Path.Combine(sandbox.Root, "App", "First.cs")));
        await sandbox.ExpectAsync("dotnet", "build", "App");
    }

    [Fact]
    public async Task A_change_of_project_settings_is_refused()
    {
        await using var sandbox = await CreateAsync();

        var refused = await sandbox.RunCodeAsync("""
            var project = Solution.Projects.First();
            await ApplyAsync(project.WithCompilationOptions(project.CompilationOptions.WithOutputKind(OutputKind.ConsoleApplication)).Solution)
            """);

        Assert.Contains("Edit the project file", refused.Error, StringComparison.Ordinal);
    }
}
