// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace MeowSharp.EndToEnd.Tests;

public sealed partial class DiagnosticsTests
{
    // One line per diagnostic, in the form that BuildAsync makes from the output of a build.
    private const string List = """
        (await DiagnosticsAsync()).Select(d => (d, p: d.Location.GetLineSpan()))
            .Select(x => $"{Path.GetFileName(x.p.Path)}({x.p.StartLinePosition.Line + 1},{x.p.StartLinePosition.Character + 1}): {x.d.Severity.ToString().ToLower()} {x.d.Id}")
            .Distinct().Order(StringComparer.Ordinal)
        """;

    [Fact]
    public async Task They_are_those_of_a_build()
    {
        await using var sandbox = CreateSandbox();
        var built = await BuildAsync(sandbox);

        var answer = await sandbox.RunCodeAsync(List);

        Assert.True(answer.ExitCode == 0, answer.ToString());
        Assert.Equal(built, answer.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Empty(answer.Error);

        // A new daemon takes them from the cache. The analyzers are older than it, but not older than the first one.
        await sandbox.EndDaemonAsync();
        await sandbox.RunCodeAsync(List);
        await sandbox.EndDaemonAsync();
        var known = await sandbox.RunCodeAsync(List);
        var compiled = await sandbox.RunCodeAsync("Solution.Projects.Count(p => p.TryGetCompilation(out _))");
        Assert.Equal(built, known.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal("0", compiled.Output.Trim());

        // Each of these stands for a setting or a source of diagnostics. Without them, the comparison would prove little.
        string[] ids = ["CS0219", "CS0612", "CS1030", "CA1805", "MEOW001", "MEOW002"];
        Assert.All(ids, id => Assert.Contains(built, d => d.EndsWith(id, StringComparison.Ordinal)));
        Assert.Contains(built, d => d.Contains("error CS0219", StringComparison.Ordinal));
        Assert.DoesNotContain(built, d => d.EndsWith("CS0168", StringComparison.Ordinal));
        Assert.Single(built, d => d.EndsWith("CS0612", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_old_analyzer_is_reported_until_it_is_built()
    {
        await using var sandbox = CreateSandbox();
        await BuildAsync(sandbox);
        var before = await sandbox.RunCodeAsync(List);
        Assert.Contains("MEOW001", before.Output, StringComparison.Ordinal);

        sandbox.Write("Rules/Rules.cs", Rules.Replace("MEOW001", "MEOW009", StringComparison.Ordinal));
        var old = await sandbox.RunCodeAsync(List);
        await BuildAsync(sandbox);
        var after = await sandbox.RunCodeAsync(List);

        Assert.Contains("BUILD: The analyzer Rules is older than its source", old.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Rules", after.Error, StringComparison.Ordinal);
        Assert.Contains("MEOW009", after.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("MEOW001", after.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_analyzer_that_is_not_built_is_named_and_does_not_stop_a_search()
    {
        await using var sandbox = CreateSandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "All.slnx");
        const string Search = """
            var app = await Solution.Projects.First(p => p.Name.StartsWith("App")).GetCompilationAsync();
            await SymbolFinder.FindImplementationsAsync(app.GetTypeByMetadataName("System.IDisposable"), Solution);
            app.GetTypeByMetadataName("Made") is not null
            """;

        var before = await sandbox.RunCodeAsync(Search);
        await BuildAsync(sandbox);
        var after = await sandbox.RunCodeAsync(Search);

        Assert.Equal("False", before.Output.Trim());
        Assert.StartsWith("INCOMPLETE: 2 projects: The analyzer ", before.Error, StringComparison.Ordinal);
        Assert.Contains("Rules.dll doesn't exist", before.Error, StringComparison.Ordinal);
        Assert.Contains("Build the solution.", before.Error, StringComparison.Ordinal);
        Assert.Equal("True", after.Output.Trim());
        Assert.Empty(after.Error);
    }

    [Fact]
    public async Task Messages_of_a_restore_are_apart_from_the_code()
    {
        await using var sandbox = new Sandbox();

        // NuGet warns about a package that the framework contains.
        sandbox.Write("Directory.Build.targets", "<Project><ItemGroup><PackageReference Include=\"NETStandard.Library\" Version=\"2.0.3\" /></ItemGroup></Project>");
        await sandbox.ExpectAsync("dotnet", "restore", "App");

        var asked = await sandbox.RunCodeAsync("(await DiagnosticsAsync()).Length");
        var other = await sandbox.RunCodeAsync("1");

        Assert.Equal("0", asked.Output.Trim());
        Assert.StartsWith("BUILD: NuGet: App: Warning NU1510: ", asked.Error, StringComparison.Ordinal);
        Assert.Empty(other.Error);
    }

    [Fact]
    public async Task A_changed_solution_is_checked_without_writing()
    {
        await using var sandbox = new Sandbox();
        await sandbox.ExpectAsync("dotnet", "restore", "App");

        var answer = await sandbox.RunCodeAsync("""
            var first = Solution.Projects.Single().Documents.Single(d => d.Name == "First.cs");
            var changed = first.WithText(SourceText.From("class First : Missing;"));
            Console.WriteLine((await DiagnosticsAsync(changed.Project.Solution)).Single().Id);
            Console.WriteLine((await DiagnosticsAsync(changed.Project)).Single().Id);
            Console.WriteLine((await DiagnosticsAsync()).Length);
            """);

        Assert.Equal("CS0246\nCS0246\n0\n", answer.Output.ReplaceLineEndings("\n"));
    }

    private const string Rules = """
        using System.Collections.Immutable;
        using Microsoft.CodeAnalysis;
        using Microsoft.CodeAnalysis.CSharp;
        using Microsoft.CodeAnalysis.Diagnostics;

        [DiagnosticAnalyzer(LanguageNames.CSharp)]
        public class NameRule : DiagnosticAnalyzer
        {
            static readonly DiagnosticDescriptor Rule = new("MEOW001", "t", "Bad name", "c", DiagnosticSeverity.Info, true);
            public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);
            public override void Initialize(AnalysisContext context)
            {
                context.EnableConcurrentExecution();
                context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
                context.RegisterSymbolAction(
                    c => { if (c.Symbol.Name.StartsWith("Bad")) c.ReportDiagnostic(Diagnostic.Create(Rule, c.Symbol.Locations[0])); },
                    SymbolKind.NamedType);
            }
        }

        [Generator]
        public class Generator : IIncrementalGenerator
        {
            static readonly DiagnosticDescriptor Rule = new("MEOW002", "t", "Generated", "c", DiagnosticSeverity.Warning, true);
            public void Initialize(IncrementalGeneratorInitializationContext context) =>
                context.RegisterSourceOutput(
                    context.SyntaxProvider.CreateSyntaxProvider(
                        (n, _) => n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax { Identifier.Text: "Code" },
                        (c, _) => c.Node.GetLocation()),
                    (c, place) =>
                    {
                        c.ReportDiagnostic(Diagnostic.Create(Rule, place));
                        c.AddSource("made.cs", "class Made { public const int Value = 1; }");
                    });
        }
        """;

    private static Sandbox CreateSandbox()
    {
        var sandbox = new Sandbox();
        sandbox.Write("All.slnx", """
            <Solution><Project Path="App/App.csproj" /><Project Path="Rules/Rules.csproj" /></Solution>
            """);
        sandbox.Write("Rules/Rules.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>netstandard2.0</TargetFramework>
                <LangVersion>latest</LangVersion>
                <NoWarn>$(NoWarn);RS1036;RS1038;RS1041;RS2008</NoWarn>
              </PropertyGroup>
              <ItemGroup><PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="5.0.0" PrivateAssets="all" /></ItemGroup>
            </Project>
            """);
        sandbox.Write("Rules/Rules.cs", Rules);
        sandbox.Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;netstandard2.0</TargetFrameworks>
                <LangVersion>latest</LangVersion>
                <NoWarn>$(NoWarn);CS0168</NoWarn>
                <WarningsAsErrors>CS0219</WarningsAsErrors>
                <EnableNETAnalyzers>true</EnableNETAnalyzers>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Rules/Rules.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
              </ItemGroup>
            </Project>
            """);
        sandbox.Write(".editorconfig", """
            root = true
            [*.cs]
            dotnet_diagnostic.MEOW001.severity = warning
            dotnet_diagnostic.MEOW009.severity = warning
            dotnet_diagnostic.CA1805.severity = warning
            [Quiet.cs]
            dotnet_diagnostic.MEOW001.severity = none
            """);
        sandbox.Write("App/Quiet.cs", "class BadButQuiet;");
        sandbox.Write("App/First.cs", """
            using System;
            #if NETSTANDARD
            #warning Only here
            #endif
            class BadName;
            class Code
            {
                int _zero = 0;
                [Obsolete] static void Old() { }
                public int Run()
                {
                    int unused;
                    int assigned = 1;
                    Old();
            #pragma warning disable CS0612
                    Old();
            #pragma warning restore CS0612
                    return _zero++ + Made.Value;
                }
            }
            """);
        return sandbox;
    }

    /// <summary>Builds everything anew and returns what it reports about source files.</summary>
    private static async Task<string[]> BuildAsync(Sandbox sandbox)
    {
        await sandbox.ExpectAsync("dotnet", "build", "Rules");
        var build = await sandbox.RunAsync("dotnet", ["build", "All.slnx", "--no-incremental", "-tl:off"]);
        return
        [
            .. BuildLine().Matches(build.Output)
                .Select(m => $"{m.Groups["file"]}({m.Groups["place"]}): {m.Groups["severity"]} {m.Groups["id"]}")
                .Distinct().Order(StringComparer.Ordinal),
        ];
    }

    [GeneratedRegex(@"(?<file>\w+\.cs)\((?<place>\d+,\d+)\): (?<severity>error|warning) (?<id>\w+):")]
    private static partial Regex BuildLine();
}
