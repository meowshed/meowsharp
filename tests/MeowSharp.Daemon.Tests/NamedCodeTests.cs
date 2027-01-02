// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon.Tests;

public sealed class NamedCodeTests
{
    [Fact]
    public async Task Directives_above_a_declaration_survive_its_rewrite()
    {
        using var code = new TestCode(("a.cs", """
            class A
            {
            #if true
                void One() { }
            #endif
                // Two.
                void Two() { }
            }

            """));

        await code.WriteAsync(await code.Named().RewriteAsync("A.Two", "    void Three() { }"));

        Assert.Equal(
            """
            class A
            {
            #if true
                void One() { }
            #endif
                void Three() { }
            }

            """,
            code.Read("a.cs"));
    }

    [Fact]
    public async Task A_field_declared_with_others_is_not_rewritten()
    {
        using var code = new TestCode(("a.cs", "class A { int a = 1, b = 2; int c; }"));

        await Assert.ThrowsAsync<ArgumentException>(() => code.Named().RewriteAsync("A.a", ""));
        var changed = await code.Named().RewriteAsync("A.c", "");

        Assert.Equal("class A { int a = 1, b = 2; }", await TextAsync(changed));
    }

    [Fact]
    public async Task Both_parts_of_a_partial_member_are_shown_and_edited()
    {
        using var code = new TestCode(("a.cs", "partial class A\n{\n    partial void Do();\n    partial void Do() { int x = 1; }\n}\n"));

        var source = await code.Named().SourceAsync("A.Do");
        var changed = await code.Named().ReplaceAsync("A.Do", "x = 1", "x = 2");

        Assert.Equal("// a.cs:3\n    partial void Do();\n\n// a.cs:4\n    partial void Do() { int x = 1; }", source);
        Assert.Contains("x = 2", await TextAsync(changed), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Form_feeds_in_a_file_survive_an_edit()
    {
        using var code = new TestCode(("a.cs", "class A { string s = @\"\f\"; int i = 1; }"));

        Assert.Equal("class A { string s = @\"\f\"; int i = 2; }", await TextAsync(await code.Named().ReplaceAsync("A", "i = 1", "i = 2")));
    }

    [Fact]
    public void Only_csharp_files_are_added()
    {
        using var code = new TestCode();

        Assert.Throws<ArgumentException>(() => code.Named().AddFile("data.json", "{}"));
    }

    private static async Task<string> TextAsync(Solution solution) =>
        (await solution.Projects.Single().Documents.Single().GetTextAsync(TestContext.Current.CancellationToken)).ToString();
}
