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

    [Theory]
    [InlineData("Result", "T:Result")]
    [InlineData("Result<T>", "T:Result`1")]
    [InlineData("Space.Inner<K, V>", "T:Space.Inner`2")]
    [InlineData("Result<T>.Get<U>(int)", "M:Result`1.Get``1(System.Int32)")]
    [InlineData("Result<T>.Get<U>", "M:Result`1.Get``1(System.Int32)")]
    [InlineData("Foo.IFoo.Bar()", "M:Foo.IFoo#Bar")]
    [InlineData("Foo.this[int]", "P:Foo.Item(System.Int32)")]
    [InlineData("Foo.operator +(Foo, Foo)", "M:Foo.op_Addition(Foo,Foo)")]
    [InlineData("Foo.Foo(int)", "M:Foo.#ctor(System.Int32)")]
    [InlineData("Foo.Foo", "M:Foo.#ctor(System.Int32)")]
    [InlineData("Foo", "T:Foo")]
    public async Task Names_as_the_messages_list_them_are_found(string name, string id)
    {
        using var code = new TestCode(("a.cs", """
            class Result;
            class Result<T> { public U Get<U>(int i) => default; }
            namespace Space { class Inner<K, V>; }
            interface IFoo { void Bar(); }
            class Foo(int n) : IFoo { void IFoo.Bar() { } public int this[int i] => n; public static Foo operator +(Foo a, Foo b) => a; }
            """));

        Assert.Equal(id, (await code.Named().FindAsync(name)).GetDocumentationCommentId());
    }

    [Fact]
    public async Task A_type_with_a_part_for_one_framework_is_one_type()
    {
        using var code = new TestCode(["App (net10.0)", "App (net11.0)"], ("a.cs", "partial class A { int a; }"), ("b.cs", "partial class A { int b; }"));
        var solution = code.Solution.RemoveDocument(code.Document("a.cs").Id);
        var named = new MeowSharp.Daemon.Scripting.NamedCode(solution, code.Root, TestContext.Current.CancellationToken);

        Assert.Equal("// a.cs:1\npartial class A { int a; }\n\n// b.cs:1\npartial class A { int b; }", await named.SourceAsync("A"));
    }

    [Fact]
    public void Only_csharp_files_are_added()
    {
        using var code = new TestCode();

        Assert.Throws<ArgumentException>(() => code.Named().AddFile("data.json", "{}"));
    }

    private static async Task<string> TextAsync(Solution solution) =>
        (await solution.Projects.Single().Documents.Single().GetTextAsync(TestContext.Current.CancellationToken)).ToString();

    [Fact]
    public async Task A_type_in_several_places_cannot_be_written_as_one()
    {
        using var code = new TestCode(("a.cs", "partial class A { int x; }"), ("b.cs", "partial class A { int y; }"));

        var error = await Assert.ThrowsAsync<ArgumentException>(() => code.Named().RewriteAsync("A", "class A { }"));

        Assert.StartsWith("A is declared in 2 places.", error.Message, StringComparison.Ordinal);
    }
}
