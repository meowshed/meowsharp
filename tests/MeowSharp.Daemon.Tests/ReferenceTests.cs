// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using MeowSharp.Daemon.References;

namespace MeowSharp.Daemon.Tests;

public sealed class ReferenceTests
{
    private const string Parts = """
        using System;
        using System.Collections;
        using System.Collections.Generic;
        class Bag : IEnumerable<int>
        {
            public void Add(int item) { }
            public void Add(object item) { }
            public IEnumerator<int> GetEnumerator() => null;
            IEnumerator IEnumerable.GetEnumerator() => null;
        }
        class Row { public int Length => 1; public int this[int i] => i; public Row Slice(int from, int count) => this; }
        class Box { public int F; }
        class Pair { public void Deconstruct(out int a, out int b) { a = b = 0; } }
        record Order(int Id, string Name);

        """;

    [Theory]
    [InlineData("Bag M() => [1];", "Bag.#ctor:Call Bag.Add(System.Int32):Call")]
    [InlineData("Bag M(byte b) => [b];", "Bag.#ctor:Call Bag.Add(System.Int32):Call")]
    [InlineData("Bag M(int[] a) => [.. a];", "Bag.#ctor:Call Bag.Add(System.Int32):Call")]
    [InlineData("int[] M(Bag b) => [.. b];", "Bag.GetEnumerator:Call")]
    [InlineData("int M(Row r) => r[^1];", "Row.Item(System.Int32):Read Row.Length:Read")]
    [InlineData("int? M(Row r, Index i) => r?[i];", "Row.Item(System.Int32):Read Row.Length:Read")]
    [InlineData("Row M(Row r) => r[1..];", "Row.Length:Read Row.Slice(System.Int32,System.Int32):Call")]
    [InlineData("int M(Row r) => r[1];", "Row.Item(System.Int32):Read")]
    [InlineData("bool M(Row r) => r is [1, .. var rest];", "Row.Item(System.Int32):Read Row.Length:Read Row.Slice(System.Int32,System.Int32):Call")]
    [InlineData("bool M(Pair p) => p is (1, 2);", "Pair.Deconstruct(System.Int32@,System.Int32@):Call")]
    [InlineData("void M(List<Pair> p) { foreach (var (a, b) in p) { } }", "Pair.Deconstruct(System.Int32@,System.Int32@):Call")]
    public async Task It_sees_what_the_code_uses_without_a_name(string member, string expected)
    {
        using var code = new TestCode(("a.cs", $"{Parts}class User {{ {member} }}"));
        var index = await IndexAsync(code);

        var found = index.All.Where(r => r.From.Id.Contains("User.M", StringComparison.Ordinal) && r.To.Assembly == "App" && r.Kind != ReferenceKind.Type)
            .Select(r => $"{r.To.Id[2..]}:{r.Kind}").Distinct().Order(StringComparer.Ordinal);

        Assert.Equal(expected, string.Join(' ', found));
    }

    [Theory]
    [InlineData("_ = b.F", ReferenceKind.Read)]
    [InlineData("b.F = 1", ReferenceKind.Write)]
    [InlineData("(b.F, _) = (1, 2)", ReferenceKind.Write)]
    [InlineData("int.TryParse(\"1\", out b.F)", ReferenceKind.Write)]
    [InlineData("b.F += 1", ReferenceKind.ReadWrite)]
    [InlineData("b.F++", ReferenceKind.ReadWrite)]
    [InlineData("--b.F", ReferenceKind.ReadWrite)]
    [InlineData("Interlocked.Increment(ref b.F)", ReferenceKind.ReadWrite)]
    [InlineData("_ = nameof(b.F)", ReferenceKind.Name)]
    public async Task It_tells_how_a_field_is_used(string statement, ReferenceKind expected)
    {
        using var code = new TestCode(("a.cs", $"using System.Threading; class Box {{ public int F; }} class User {{ void M(Box b) {{ {statement}; }} }}"));

        Assert.Equal([expected], (await IndexAsync(code)).To(new SymbolName("App", "F:Box.F")).Select(r => r.Kind));
    }

    [Fact]
    public async Task It_sees_the_end_of_a_using_over_a_type_parameter()
    {
        using var code = new TestCode(("a.cs", "class User { void M<T>(T t) where T : System.IDisposable { using (t) { } } }"));

        Assert.Single((await IndexAsync(code)).All, r => r.To.Id == "M:System.IDisposable.Dispose");
    }

    [Fact]
    public async Task The_properties_of_a_record_are_declared()
    {
        using var code = new TestCode(("a.cs", "record Order(\n    int Id,\n    string Name)\n{\n    public string Name { get; } = Name;\n}"));

        var declared = (await IndexAsync(code)).Declarations.Where(d => d.Name.Id.StartsWith("P:", StringComparison.Ordinal)).Select(d => $"{d.Name}:{d.Line}");

        Assert.Equal(["P:Order.Id:2", "P:Order.Name:5"], declared.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("class A { int P { get; } = End.Run(); } class Start { void M() => new A(); }", "-> A.#ctor -> A.P -> End.Run")]
    [InlineData("class A { int f = End.Run(); A() { } public A(int i) : this() { } } class Start { void M() => new A(1); }", "-> A.#ctor(System.Int32) -> A.#ctor -> A.f -> End.Run")]
    [InlineData("class B(int i); class A(int i) : B(End.Run()); class Start { void M() => new A(1); }", "-> A.#ctor(System.Int32) -> End.Run")]
    [InlineData("class B { protected B() => End.Run(); } class A : B; class Start { void M() => new A(); }", "-> A.#ctor -> B.#ctor -> End.Run")]
    [InlineData("class A { public static int F = End.Run(); } class Start { int M() => A.F; }", "~> A.#cctor -> A.F -> End.Run")]
    [InlineData("class A { static int f = End.Run(); public static void G() { } } class Start { void M() => A.G(); }", "-> A.G ~> A.#cctor -> A.f -> End.Run")]
    [InlineData("class A { static A() => End.Run(); } class Start { void M() => new A(); }", "-> A.#ctor ~> A.#cctor -> End.Run")]
    [InlineData("class A { static int f = End.Run(); public int G; } class Start { int M(A a) => a.G; }", "")]
    [InlineData("class A { static int f = End.Run(); public const int G = 1; } class Start { int M() => A.G; }", "")]
    [InlineData("class A { int f = End.Run(); public static void G() { } } class Start { void M() => A.G(); }", "")]
    [InlineData("record A { int f = End.Run(); } class Start { A M(A a) => a with { }; }", "")]
    public async Task The_call_graph_follows_what_a_constructor_and_the_first_use_of_a_type_run(string text, string expected)
    {
        using var code = new TestCode(("a.cs", $"{text} static class End {{ public static int Run() => 1; }}"));
        var index = await IndexAsync(code);
        var calls = new CallGraph(index, 20, null, null);
        var (start, end) = (index.Declarations.Single(d => d.Name.Id.StartsWith("M:Start.M", StringComparison.Ordinal)).Name, new SymbolName("App", "M:End.Run"));

        var way = calls.Path(start, end, TestContext.Current.CancellationToken);

        Assert.Equal(expected, string.Join(' ', way.Select(c => $"{(c.IsCertain ? "->" : "~>")} {c.To.Id[2..]}")));
        Assert.Equal(way.Count > 0, calls.Reaching(end, TestContext.Current.CancellationToken).Any(c => c.From == start));
    }

    private static Task<ReferenceIndex> IndexAsync(TestCode code) => ReferenceIndex.CreateAsync(code.Solution, TestContext.Current.CancellationToken);
}
