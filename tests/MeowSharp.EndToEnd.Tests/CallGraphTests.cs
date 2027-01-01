// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class CallGraphTests
{
    private const string Code = """
        using System;
        using System.Linq;
        interface IStore { void Save(); }
        class FileStore : IStore { public void Save() => Disk.Write(); }
        class NullStore : IStore { public void Save() { } }
        static class Disk { public static void Write() { } }
        class Page(IStore store)
        {
            public void OnPost() { var all = new[] { 1 }.Select(x => { Helper(); return x; }).ToList(); void Helper() => store.Save(); }
            public void OnGet() => Loop(3);
            void Loop(int n) { if (n > 0) Loop(n - 1); else Even(); }
            void Even() => Loop(0);
            public event Action Done;
            public void Listen() => Done += Saved;
            void Saved() => Disk.Write();
        }
        abstract class Shape { public abstract int Area { get; } public int Twice => Area * 2; }
        class Square : Shape { public override int Area => Side.Get(); }
        static class Side { public static int Get() => 1; }
        class Eager { readonly int _side = Side.Get(); public static Eager Make() => new(); }
        """;

    [Fact]
    public async Task It_finds_the_way_through_interfaces_overrides_and_lambdas()
    {
        await using var sandbox = await CreateAsync();

        var answer = await sandbox.RunCodeAsync("""
            var calls = await CallsAsync();
            async Task Way(string from, string to)
            {
                var way = calls.Path(await NameAsync(from), await NameAsync(to));
                Console.WriteLine(way.Count == 0 ? "none" : string.Join(" ", way.Select(c => $"{(c.IsCertain ? "->" : "~>")} {c.To.Id[2..]}")));
            }
            await Way("Page.OnPost", "Disk.Write");
            await Way("Shape.Twice", "Side.Get");
            await Way("Page.Listen", "Disk.Write");
            await Way("Eager.Make", "Side.Get");
            await Way("Page.OnGet", "Disk.Write");
            await Way("Page.Loop", "Page.Loop");
            calls.Path(await NameAsync("Page.OnPost"), await NameAsync("Disk.Write"))
            """);

        Assert.Equal(
            """
            -> IStore.Save ~> FileStore.Save -> Disk.Write
            -> Shape.Area ~> Square.Area -> Side.Get
            ~> Page.Saved -> Disk.Write
            -> Eager.#ctor -> Eager._side -> Side.Get
            none
            -> Page.Loop(System.Int32)
            First.cs:9: M:Page.OnPost calls M:IStore.Save
              M:IStore.Save can be M:FileStore.Save
            First.cs:4: M:FileStore.Save calls M:Disk.Write

            """,
            answer.Output,
            ignoreLineEndingDifferences: true);
        Assert.Empty(answer.Error);
    }

    [Fact]
    public async Task What_reaches_a_member_is_the_reverse_of_what_it_is_reached_from()
    {
        await using var sandbox = await CreateAsync();

        var answer = await sandbox.RunCodeAsync("""
            var calls = await CallsAsync();
            var names = (await ReferencesAsync()).Declarations.Where(d => !d.IsGenerated && !d.Name.Id.StartsWith("T:")).Select(d => d.Name).Distinct().ToList();
            var down = names.SelectMany(a => calls.ReachedFrom(a).Where(c => names.Contains(c.To)).Select(c => (a, b: c.To))).ToHashSet();
            var up = names.SelectMany(b => calls.Reaching(b).Where(c => names.Contains(c.From)).Select(c => (a: c.From, b))).ToHashSet();
            Console.WriteLine($"{down.Count > 20} {down.SetEquals(up)}");
            """);

        Assert.Equal("True True", answer.Output.Trim());
    }

    [Fact]
    public async Task It_names_what_it_did_not_follow()
    {
        await using var sandbox = await CreateAsync();

        var answer = await sandbox.RunCodeAsync("""
            var calls = await CallsAsync(maxTargets: 1);
            calls.Path(await NameAsync("Page.OnPost"), await NameAsync("Disk.Write")).Count
            """);
        var outside = await sandbox.RunCodeAsync("""
            (await CallsAsync(where: r => !r.From.Id.Contains("Page"))).ReachedFrom(await NameAsync("Page.OnPost")).Count
            """);

        Assert.Equal("0", answer.Output.Trim());
        Assert.StartsWith("LEFT OUT: the call graph didn't follow 1 member(s) with too many implementations: M:IStore.Save (2).", answer.Error, StringComparison.Ordinal);
        Assert.Equal("0", outside.Output.Trim());
    }

    [Fact]
    public async Task A_script_can_add_what_a_framework_calls()
    {
        await using var sandbox = await CreateAsync();

        var answer = await sandbox.RunCodeAsync("""
            var calls = await CallsAsync(links: [(await NameAsync("NullStore.Save"), await NameAsync("Page.Saved"))]);
            Console.WriteLine(calls.Reaching(await NameAsync("Disk.Write")).Any(c => c.From.Id == "M:NullStore.Save"));
            calls.Path(await NameAsync("NullStore.Save"), await NameAsync("Disk.Write"))
            """);

        Assert.Equal(
            """
            True
              M:NullStore.Save can lead to M:Page.Saved
            First.cs:15: M:Page.Saved calls M:Disk.Write

            """,
            answer.Output,
            ignoreLineEndingDifferences: true);
    }

    private static async Task<Sandbox> CreateAsync()
    {
        var sandbox = new Sandbox();
        sandbox.Write("App/First.cs", Code);
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        return sandbox;
    }
}
