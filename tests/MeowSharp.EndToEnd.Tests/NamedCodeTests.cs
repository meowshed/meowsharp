// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class NamedCodeTests : ChangeTestBase
{
    private const string Shop = """
        namespace Shop;

        /// <summary>An order.</summary>
        class Order
        {
            int _count = 1;

            public Order(int count) => _count = count;

            // Sends it.
            public int Submit() => _count;

            public int Submit(string to)
            {
                return to.Length;
            }

            class Line { int _count = 2; public int Count => _count; }
        }

        """;

    [Fact]
    public async Task A_name_finds_one_thing_or_lists_what_there_is()
    {
        await using var sandbox = await CreateAsync();
        sandbox.Write("App/First.cs", Shop);
        sandbox.Write("App/Line.cs", "class Line;");

        var found = await RunAsync(sandbox, """
            foreach (var name in new[] { "Order", "Shop.Order", "Order._count", "Line._count", "Order.Submit(string)", "Order.Order", "Line" })
                Console.WriteLine((await FindAsync(name)).Locations[0].GetLineSpan().StartLinePosition.Line + 1);
            """);
        var ambiguous = await sandbox.RunCodeAsync("await FindAsync(\"Order.Submit\")");
        var misspelled = await sandbox.RunCodeAsync("await SourceAsync(\"Order.Sumbit\")");
        var unknown = await sandbox.RunCodeAsync("await FindAsync(\"Ordr\")");

        Assert.Equal("4\n4\n6\n18\n13\n8\n1\n", found);
        Assert.Contains("ambiguous", ambiguous.Error, StringComparison.Ordinal);
        Assert.Contains("  Order.Submit(string) at First.cs:13", ambiguous.Error, StringComparison.Ordinal);
        Assert.Contains("Nothing is named Order.Sumbit. The most similar names:\n  Order.Submit() at First.cs:11", misspelled.Error, StringComparison.Ordinal);
        Assert.Contains("  Order at First.cs:4", unknown.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_projects_that_declare_the_name_are_compiled()
    {
        await using var sandbox = await CreateAsync();
        sandbox.Write("App/First.cs", Shop);

        var compiled = await RunAsync(sandbox, """
            var two = Solution.AddProject("Other", "Other", LanguageNames.CSharp)
                .AddDocument("Other.cs", "class Parcel { Shop.Order order; void Submit() { } }").Project.Solution;
            bool IsCompiled() => two.Projects.Single(p => p.Name == "Other").TryGetCompilation(out _);
            await FindAsync("Order.Submit()", two);
            Console.WriteLine(IsCompiled());
            Console.WriteLine((await FindAsync("Parcel.Submit", two)).Kind);
            Console.WriteLine(IsCompiled());
            """);

        Assert.Equal("False\nMethod\nTrue\n", compiled);
    }

    [Fact]
    public async Task Source_is_the_whole_declaration_with_its_place()
    {
        await using var sandbox = await CreateAsync();
        sandbox.Write("App/First.cs", Shop);

        Assert.Equal("// First.cs:10\n    // Sends it.\n    public int Submit() => _count;\n", await RunAsync(sandbox, "await SourceAsync(\"Order.Submit()\")"));
        Assert.Equal("// First.cs:6\n    int _count = 1;\n", await RunAsync(sandbox, "await SourceAsync(\"Order._count\")"));
        Assert.Equal($"// First.cs:1\n{Shop}", await RunAsync(sandbox, "await SourceAsync(\"First.cs\")"));
    }

    [Fact]
    public async Task Source_leaves_out_what_a_generator_wrote_and_names_it()
    {
        await using var sandbox = await CreateAsync();
        sandbox.Write("App/First.cs", """
            using System.Text.RegularExpressions;
            partial class Words
            {
                [GeneratedRegex("a+")]
                private static partial Regex Word();
            }

            """);

        var answer = await RunAsync(sandbox, "await SourceAsync(\"Words\")");

        Assert.Contains("private static partial Regex Word();", answer, StringComparison.Ordinal);
        Assert.EndsWith("// Generated parts aren't shown: RegexGenerator.g.cs", answer.TrimEnd(), StringComparison.Ordinal);
        Assert.Equal(1, answer.Split("class Words").Length - 1);
    }

    [Fact]
    public async Task Edits_add_up_and_stay_inside_the_named_declaration()
    {
        await using var sandbox = await CreateAsync();
        sandbox.Write("App/First.cs", Shop.ReplaceLineEndings("\r\n"));

        await RunAsync(sandbox, """
            var s = await ReplaceAsync("Order._count", "1", "5");
            s = await ReplaceAsync("Order.Submit(string)", "{\n        return", "{\n        // Counts.\n        return", s);
            s = await RewriteAsync("Order.Submit()", "    public int Submit() => 7;", s);
            s = await RewriteAsync("Order.Order", "", s);
            s = await ReplaceAsync("First.cs", "namespace Shop;", "namespace Store;", s);
            await ApplyAsync(AddFile("New/Made.cs", "class Made;\n", s));
            """);

        var expected = Shop.Replace("_count = 1", "_count = 5", StringComparison.Ordinal)
            .Replace("        return", "        // Counts.\n        return", StringComparison.Ordinal)
            .Replace("    // Sends it.\n    public int Submit() => _count;", "    public int Submit() => 7;", StringComparison.Ordinal)
            .Replace("\n    public Order(int count) => _count = count;\n", "", StringComparison.Ordinal)
            .Replace("Shop", "Store", StringComparison.Ordinal);
        Assert.Equal(expected.ReplaceLineEndings("\r\n"), sandbox.Read("App/First.cs"));
        Assert.Equal("class Made;\r\n", sandbox.Read("App/New/Made.cs"));
    }

    [Fact]
    public async Task An_edit_that_does_not_fit_is_refused()
    {
        await using var sandbox = await CreateAsync();
        sandbox.Write("App/First.cs", Shop);

        await RefusesAsync("await ReplaceAsync(\"Order.Submit()\", \"return\", \"x\")", "0 times in Order.Submit(), not once");
        await RefusesAsync("await ReplaceAsync(\"Order\", \"_count\", \"x\")", "times in Order, not once");
        await RefusesAsync("await ReplaceAsync(\"Frist.cs\", \"a\", \"b\")", "  First.cs");
        await RefusesAsync("AddFile(\"First.cs\", \"\")", "already exists");
        await RefusesAsync("AddFile(\"../Outside.cs\", \"\")", "isn't in the directory of a project");

        async Task RefusesAsync(string code, string message) =>
            Assert.Contains(message, (await sandbox.RunCodeAsync(code)).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Built_syntax_is_formatted_and_the_code_around_it_is_not()
    {
        await using var sandbox = await CreateAsync();
        sandbox.Write("App/First.cs", "class First\n{\n    void Odd( ) {  }\n    void Run(string path) { }\n}\n");

        await RunAsync(sandbox, """
            var run = await FindAsync("First.Run");
            var editor = new SolutionEditor(Solution);
            var file = await editor.GetDocumentEditorAsync(Doc("First.cs", Solution).Id);
            file.AddParameter(
                await run.DeclaringSyntaxReferences[0].GetSyntaxAsync(),
                file.Generator.ParameterDeclaration("depth", SyntaxFactory.ParseTypeName("System.Int32").WithAdditionalAnnotations(Simplifier.Annotation)));
            await ApplyAsync(editor.GetChangedSolution());
            """);

        Assert.Equal("class First\n{\n    void Odd( ) {  }\n    void Run(string path, int depth) { }\n}\n", sandbox.Read("App/First.cs"));
    }

    [Fact]
    public async Task An_edit_reaches_every_target_framework()
    {
        await using var sandbox = new Sandbox();
        sandbox.Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFrameworks>net11.0;netstandard2.0</TargetFrameworks><LangVersion>latest</LangVersion></PropertyGroup>
            </Project>
            """);
        await sandbox.ExpectAsync("dotnet", "restore", "App");

        var answer = await RunAsync(sandbox, """
            var s = await ReplaceAsync("First", "First;", "First : Base { }");
            await ApplyAsync(AddFile("Base.cs", "class Base { }", s))
            """);

        Assert.StartsWith("2 file(s) differ, written. Diagnostics: 0 new, 0 gone.", answer, StringComparison.Ordinal);
    }
}
