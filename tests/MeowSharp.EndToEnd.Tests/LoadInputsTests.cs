// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

/// <summary>What a load depends on besides the C# files of the projects.</summary>
public sealed class LoadInputsTests
{
    private const string Types = "string.Join(\" \", (await Solution.Projects.First().GetCompilationAsync()).Assembly.GlobalNamespace.GetTypeMembers().Select(t => t.Name).Order())";

    [Fact]
    public async Task A_replaced_assembly_is_seen_whatever_its_time_is()
    {
        await using var sandbox = new Sandbox();
        foreach (var (version, code) in new[] { ("one", "public static class Lib { public static void Old() { } }"), ("two", "public static class Lib { }") })
        {
            sandbox.Write($"{version}/Lib.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            sandbox.Write($"{version}/Lib.cs", code);
        }

        sandbox.Write("App/App.csproj", Project("<ItemGroup><Reference Include=\"Lib\"><HintPath>../lib/Lib.dll</HintPath></Reference></ItemGroup>"));
        sandbox.Write("App/First.cs", "class First { void M() => Lib.Old(); }");
        await Task.WhenAll(
            sandbox.ExpectAsync("dotnet", "build", "one", "-o", "out/one"),
            sandbox.ExpectAsync("dotnet", "build", "two", "-o", "out/two"),
            sandbox.ExpectAsync("dotnet", "restore", "App"));
        Directory.CreateDirectory(Path.Combine(sandbox.Root, "lib"));
        var library = Path.Combine(sandbox.Root, "lib", "Lib.dll");
        File.Copy(Path.Combine(sandbox.Root, "out/one/Lib.dll"), library);
        const string Errors = "(await DiagnosticsAsync(minimum: DiagnosticSeverity.Error)).Select(d => d.Id)";
        Assert.Equal("(empty)", await PrintAsync(sandbox, Errors));

        File.Copy(Path.Combine(sandbox.Root, "out/two/Lib.dll"), library, overwrite: true);
        File.SetLastWriteTimeUtc(library, DateTime.UtcNow.AddYears(-1));

        Assert.Equal("CS0117", await PrintAsync(sandbox, Errors));
        await sandbox.EndDaemonAsync();
        Assert.Equal("CS0117", await PrintAsync(sandbox, Errors));
    }

    [Fact]
    public async Task Files_from_a_pattern_outside_of_the_project_come_and_go()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("App/App.csproj", Project("<ItemGroup><Compile Include=\"../Shared/**/*.cs\" /></ItemGroup>"));
        sandbox.Write("Shared/One.cs", "class One;");
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        Assert.Equal("First One", await PrintAsync(sandbox, Types));

        sandbox.Write("Shared/Deep/Two.cs", "class Two;");
        Assert.Equal("First One Two", await PrintAsync(sandbox, Types));

        File.Delete(Path.Combine(sandbox.Root, "Shared", "One.cs"));
        Assert.Equal("First Two", await PrintAsync(sandbox, Types));
    }

    [Fact]
    public async Task A_file_that_comes_during_the_load_is_not_lost()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("App/App.csproj", Project("""
            <Target Name="Late" AfterTargets="ResolveReferences" Condition="'$(DesignTimeBuild)' == 'true' And !Exists('Late.cs')">
              <WriteLinesToFile File="Late.cs" Lines="class Late%3B" />
            </Target>
            """));
        await sandbox.ExpectAsync("dotnet", "restore", "App");

        await PrintAsync(sandbox, Types);

        Assert.True(File.Exists(Path.Combine(sandbox.Root, "App", "Late.cs")));
        Assert.Equal("First Late", await PrintAsync(sandbox, Types));
    }

    [Fact]
    public async Task Settings_and_additional_files_below_the_project_come_and_go()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("App/App.csproj", Project("<ItemGroup><AdditionalFiles Include=\"**/*.txt\" /></ItemGroup>"));
        sandbox.Write("App/Deep/Second.cs", "class Second { void M() { int unused; } }");
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        const string Look = "$\"{string.Join(' ', (await DiagnosticsAsync()).Select(d => d.Severity))} {Solution.Projects.First().AdditionalDocuments.Count()}\"";
        Assert.Equal("Warning 0", await PrintAsync(sandbox, Look));

        sandbox.Write("App/Deep/.editorconfig", "[*.cs]\ndotnet_diagnostic.CS0168.severity = error\n");
        Assert.Equal("Error 0", await PrintAsync(sandbox, Look));

        sandbox.Write("App/Deep/words.txt", "word");
        Assert.Equal("Error 1", await PrintAsync(sandbox, Look));

        File.Delete(Path.Combine(sandbox.Root, "App", "Deep", ".editorconfig"));
        File.Delete(Path.Combine(sandbox.Root, "App", "Deep", "words.txt"));
        Assert.Equal("Warning 0", await PrintAsync(sandbox, Look));
    }

    [Fact]
    public async Task Packages_without_a_restore_and_a_damaged_restore_are_reported()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        Assert.DoesNotContain("INCOMPLETE", (await sandbox.StatusAsync()).Output, StringComparison.Ordinal);

        sandbox.Write("App/App.csproj", Project("""
            <ItemGroup><PackageReference Include="Not.Restored" Version="1.0.0" /></ItemGroup>
            <ItemGroup Condition="false"><PackageReference Include="Not.Meant" Version="1.0.0" /></ItemGroup>
            """));
        var added = await sandbox.StatusAsync();
        sandbox.Write("App/obj/project.assets.json", "{ \"version\":");
        var damaged = await sandbox.StatusAsync();

        Assert.Contains("INCOMPLETE: App: These packages are not restored: Not.Restored.", added.Output, StringComparison.Ordinal);
        Assert.Contains("project.assets.json can't be read", damaged.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_directory_that_cannot_be_read_does_not_stop_the_work()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("It needs a directory that forbids reading.");
            return;
        }

        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        var closed = Directory.CreateDirectory(Path.Combine(sandbox.Root, "App", "data")).FullName;
        File.SetUnixFileMode(closed, UnixFileMode.None);
        try
        {
            // MSBuild says so itself when it meets one, so the load comes before it here.
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Assert.Equal("First", await PrintAsync(sandbox, Types));
            File.SetUnixFileMode(closed, UnixFileMode.None);

            Assert.Equal("First", await PrintAsync(sandbox, Types));
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task A_time_in_the_future_causes_no_reload()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        File.SetLastWriteTimeUtc(Path.Combine(sandbox.Root, "App", "App.csproj"), DateTime.UtcNow.AddDays(1));

        await sandbox.StatusAsync();

        Assert.Contains(", loaded 1 time(s)", (await sandbox.StatusAsync()).Output, StringComparison.Ordinal);
    }

    private static string Project(string more) => $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
          {more}
        </Project>
        """;

    private static async Task<string> PrintAsync(Sandbox sandbox, string code)
    {
        var answer = await sandbox.RunCodeAsync(code);
        Assert.True(answer.ExitCode == 0, answer.ToString());
        return answer.Output.Trim();
    }
}
