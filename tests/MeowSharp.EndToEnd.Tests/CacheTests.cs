// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class CacheTests
{
    // Everything that a load decides, as a text that two daemons can be compared by.
    private const string Describe = """
        foreach (var p in Solution.Projects.OrderBy(p => p.Name))
        {
            var c = (CSharpCompilationOptions)p.CompilationOptions!;
            var o = (CSharpParseOptions)p.ParseOptions!;
            Console.WriteLine($"{p.Name} {p.AssemblyName} {p.DefaultNamespace} {p.OutputFilePath} {p.OutputRefFilePath} {p.CompilationOutputInfo.AssemblyPath}");
            Console.WriteLine($"{c.OutputKind} {c.NullableContextOptions} {c.AllowUnsafe} {c.WarningLevel} {c.GeneralDiagnosticOption} {c.OptimizationLevel} {c.Deterministic}");
            Console.WriteLine(string.Join(",", c.SpecificDiagnosticOptions.OrderBy(d => d.Key)));
            Console.WriteLine($"{o.LanguageVersion} {o.SpecifiedLanguageVersion} {o.DocumentationMode} {string.Join(",", o.PreprocessorSymbolNames.Order())} {string.Join(",", o.Features.OrderBy(f => f.Key))}");
            foreach (var d in p.Documents.Concat(p.AdditionalDocuments).Concat(p.AnalyzerConfigDocuments).OrderBy(d => d.FilePath))
                Console.WriteLine($"{d.FilePath} {d.Name} {string.Join("/", d.Folders)}");
            foreach (var r in p.ProjectReferences) Console.WriteLine($"{Solution.GetProject(r.ProjectId)!.Name} {string.Join(",", r.Aliases)}");
            foreach (var r in p.MetadataReferences.OrderBy(r => r.Display)) Console.WriteLine($"{Path.GetFileName(r.Display)} {string.Join(",", r.Properties.Aliases)}");
            foreach (var r in p.AnalyzerReferences.OrderBy(r => r.FullPath)) Console.WriteLine(r.FullPath);
            Console.WriteLine((await p.GetCompilationAsync())!.GetTypeByMetadataName("System.String")!.GetDocumentationCommentXml()!.Length > 0);
        }
        foreach (var d in await DiagnosticsAsync(minimum: DiagnosticSeverity.Info)) Console.WriteLine(d);
        """;

    [Fact]
    public async Task A_new_daemon_knows_what_MSBuild_told_an_earlier_one()
    {
        await using var sandbox = await CreateAsync();
        var loaded = await sandbox.RunCodeAsync(Describe);
        await EndDaemonAsync(sandbox, loads: 1);

        var restored = await sandbox.RunCodeAsync(Describe);

        Assert.Contains("CS0219", loaded.Output, StringComparison.Ordinal);
        Assert.Equal(loaded, restored);
        await EndDaemonAsync(sandbox, loads: 0);
    }

    [Fact]
    public async Task Diagnostics_of_an_earlier_daemon_have_all_that_scripts_use()
    {
        const string Details = """
            foreach (var d in await DiagnosticsAsync(minimum: DiagnosticSeverity.Hidden))
                Console.WriteLine($"{d} {d.Severity} {d.DefaultSeverity} {d.WarningLevel} {d.Descriptor.Category} {d.Descriptor.Title} {d.Descriptor.HelpLinkUri} {string.Join(",", d.Properties.OrderBy(p => p.Key))} {d.Location.SourceSpan} {d.Location.SourceTree?.FilePath} {d.Location.GetMappedLineSpan()} {string.Join(",", d.AdditionalLocations)}");
            """;
        await using var sandbox = await CreateAsync();
        sandbox.Write("Library/Mapped.cs", "public class Mapped { int M() {\n#line 7 \"form.txt\"\nint a = 1; return 2; } }\n");
        sandbox.Write("App/Broken.cs", "class Broken : Missing;");
        var first = await sandbox.RunCodeAsync(Details);
        await sandbox.EndDaemonAsync();

        var second = await sandbox.RunCodeAsync(Details);
        var compiled = await sandbox.RunCodeAsync("Solution.Projects.Count(p => p.TryGetCompilation(out _))");

        Assert.Contains("CS0246", first.Output, StringComparison.Ordinal);
        Assert.Contains("form.txt", first.Output, StringComparison.Ordinal);
        Assert.Equal(first, second);
        Assert.Equal("0", compiled.Output.Trim());
    }

    [Fact]
    public async Task A_change_while_no_daemon_ran_is_seen() => await Task.WhenAll(
        CheckChangeAsync("App/First.cs", "public class First { public int Changed; }", loads: 0),
        CheckChangeAsync("App/Second.cs", "public class Second;", loads: 0),
        CheckChangeAsync(
            "Library/Library.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework><DefineConstants>CHANGED</DefineConstants></PropertyGroup></Project>
            """,
            loads: 1),
        CheckChangeAsync("Directory.Build.props", "<Project><PropertyGroup><DefineConstants>CHANGED</DefineConstants></PropertyGroup></Project>", loads: 1),
        CheckChangeAsync("App/Own.props", "<Project><PropertyGroup><DefineConstants>CHANGED</DefineConstants></PropertyGroup></Project>", loads: 1),
        CheckChangeAsync(".editorconfig", "root = true\n[*.cs]\ndotnet_diagnostic.CS0219.severity = error\n", loads: 1));

    private static async Task CheckChangeAsync(string file, string text, int loads)
    {
        await using var sandbox = await CreateAsync();
        var before = await sandbox.RunCodeAsync(Describe);
        await EndDaemonAsync(sandbox, loads: 1);
        sandbox.Write(file, text);

        var cached = await sandbox.RunCodeAsync(Describe);
        await EndDaemonAsync(sandbox, loads);
        Directory.Delete(sandbox.CacheDirectory, recursive: true);
        var fresh = await sandbox.RunCodeAsync(Describe);

        Assert.NotEqual(before, cached);
        Assert.Equal(fresh, cached);
        Assert.DoesNotContain("output was cut", fresh.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_deleted_file_and_a_new_restore_are_seen()
    {
        await using var sandbox = await CreateAsync();
        await sandbox.RunCodeAsync("1");
        await EndDaemonAsync(sandbox, loads: 1);

        File.Delete(Path.Combine(sandbox.Root, "App", "First.cs"));
        Assert.Equal("0", (await sandbox.RunCodeAsync("Solution.Projects.Sum(p => p.Documents.Count(d => d.Name == \"First.cs\"))")).Output.Trim());
        await EndDaemonAsync(sandbox, loads: 0);

        File.SetLastWriteTimeUtc(Path.Combine(sandbox.Root, "App", "obj", "project.assets.json"), DateTime.UtcNow);
        await sandbox.RunCodeAsync("1");
        await EndDaemonAsync(sandbox, loads: 1);
    }

    [Fact]
    public async Task A_damaged_cache_is_ignored_and_repaired()
    {
        await using var sandbox = await CreateAsync();
        var loaded = await sandbox.RunCodeAsync(Describe);
        await EndDaemonAsync(sandbox, loads: 1);
        foreach (var file in Directory.GetFiles(sandbox.CacheDirectory))
        {
            var content = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
            content[content.Length / 2] ^= 1;
            await File.WriteAllBytesAsync(file, content, TestContext.Current.CancellationToken);
        }

        Assert.Equal(loaded, await sandbox.RunCodeAsync(Describe));
        await EndDaemonAsync(sandbox, loads: 1);
        Assert.Equal(loaded, await sandbox.RunCodeAsync(Describe));
        await EndDaemonAsync(sandbox, loads: 0);
    }

    [Fact]
    public async Task The_cache_can_be_switched_off()
    {
        await using var sandbox = new Sandbox { CacheDirectory = "off" };
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        await sandbox.RunCodeAsync("1");
        await EndDaemonAsync(sandbox, loads: 1);

        await sandbox.RunCodeAsync("1");

        await EndDaemonAsync(sandbox, loads: 1);
    }

    private static async Task<Sandbox> CreateAsync()
    {
        var sandbox = new Sandbox();
        sandbox.Write("All.slnx", """
            <Solution><Project Path="App/App.csproj" /><Project Path="Library/Library.csproj" /></Solution>
            """);
        sandbox.Write("Library/Library.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                <CheckForOverflowUnderflow>true</CheckForOverflowUnderflow>
                <NoWarn>$(NoWarn);CS0168</NoWarn>
              </PropertyGroup>
              <ItemGroup><AdditionalFiles Include="notes.txt" /></ItemGroup>
            </Project>
            """);
        sandbox.Write("Library/notes.txt", "Text");
        sandbox.Write("Library/Deep/Used.cs", "namespace Deep; public class Used { int Unused() { int a = 1; return 2; } }");
        sandbox.Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <Import Project="Own.props" />
              <PropertyGroup><TargetFramework>net11.0</TargetFramework><Nullable>enable</Nullable><RootNamespace>Other</RootNamespace></PropertyGroup>
              <ItemGroup><ProjectReference Include="../Library/Library.csproj" Aliases="lib" /></ItemGroup>
            </Project>
            """);
        sandbox.Write("App/Own.props", "<Project />");
        sandbox.Write("App/First.cs", "extern alias lib; public class First : lib::Deep.Used;");
        await sandbox.ExpectAsync("dotnet", "restore", "All.slnx");
        return sandbox;
    }

    private static async Task EndDaemonAsync(Sandbox sandbox, int loads)
    {
        var status = await sandbox.StatusAsync();
        Assert.Contains($", loaded {loads} time(s)", status.Output, StringComparison.Ordinal);
        await sandbox.EndDaemonAsync();
    }
}
