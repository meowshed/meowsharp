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
    public async Task Added_and_deleted_files_are_seen()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        AssertLoaded(await sandbox.StatusAsync(), loads: 1, files: 1, types: 1);

        sandbox.Write("App/Deep/Second.cs", "class Second; class Third;");
        AssertLoaded(await sandbox.StatusAsync(), loads: 2, files: 2, types: 3);

        File.Delete(Path.Combine(sandbox.Root, "App", "First.cs"));
        AssertLoaded(await sandbox.StatusAsync(), loads: 3, files: 1, types: 2);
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

        AssertLoaded(await sandbox.StatusAsync(), loads: 2, files: 1, types: 1);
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
