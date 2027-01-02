// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.Daemon.Tests;

public sealed class DefaultItemsTests
{
    private const string Sdk = "<Project Sdk=\"Microsoft.NET.Sdk\">";

    [Fact]
    public void A_project_that_takes_every_file_takes_a_new_one_and_loses_a_removed_one()
    {
        using var code = new TestCode(("a.cs", "class A;"), ("b.cs", "class B;"));
        code.Write("App.csproj", $"{Sdk}</Project>");
        var (a, b, c) = (code.PathOf("a.cs"), code.PathOf("b.cs"), code.PathOf(Path.Combine("In", "Deep", "c.cs")));

        var changed = DefaultItems.Update(code.Solution, new HashSet<string> { a, b }, new HashSet<string> { a, c });

        var documents = changed!.Projects.Single().Documents.ToDictionary(d => d.FilePath!);
        Assert.Equal([a, c], documents.Keys.Order(StringComparer.Ordinal).OrderBy(f => f == c));
        Assert.Equal(["In", "Deep"], documents[c].Folders);
    }

    [Theory]
    [InlineData("App.csproj", "<Project></Project>")]
    [InlineData("App.csproj", $"{Sdk}<ItemGroup><Compile Remove=\"x/**\" /></ItemGroup></Project>")]
    [InlineData("App.csproj", $"{Sdk}<PropertyGroup><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup></Project>")]
    [InlineData("Directory.Build.props", "<Project><PropertyGroup><DefaultItemExcludes>x/**</DefaultItemExcludes></PropertyGroup></Project>")]
    public void With_other_rules_only_MSBuild_knows(string file, string text)
    {
        using var code = new TestCode(("a.cs", "class A;"));
        code.Write("App.csproj", $"{Sdk}</Project>");
        code.Write(file, text);

        Assert.Null(DefaultItems.Update(code.Solution, new HashSet<string> { code.PathOf("a.cs") }, new HashSet<string> { code.PathOf("a.cs"), code.PathOf("b.cs") }));
    }

    [Fact]
    public void A_file_that_was_left_out_before_shows_that_there_are_other_rules()
    {
        using var code = new TestCode(("a.cs", "class A;"));
        code.Write("App.csproj", $"{Sdk}</Project>");
        var old = new HashSet<string> { code.PathOf("a.cs"), code.PathOf("left-out.cs") };

        Assert.Null(DefaultItems.Update(code.Solution, old, new HashSet<string>(old) { code.PathOf("b.cs") }));
    }

    [Fact]
    public void A_file_that_belongs_to_no_project_is_a_question_for_MSBuild()
    {
        using var code = new TestCode(("a.cs", "class A;"));
        code.Write("App.csproj", $"{Sdk}</Project>");
        var old = new HashSet<string> { code.PathOf("a.cs") };

        Assert.Null(DefaultItems.Update(code.Solution, old, new HashSet<string>(old) { Path.GetFullPath(Path.Combine(code.Root, "..", "b.cs")) }));
    }
}
