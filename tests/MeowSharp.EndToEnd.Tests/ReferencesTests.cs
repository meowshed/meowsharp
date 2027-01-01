// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

namespace MeowSharp.EndToEnd.Tests;

public sealed class ReferencesTests
{
    // What the code means without naming it is where a search by names fails.
    private const string Code = """
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;
        using System.Threading.Tasks;
        [assembly: Mark]
        /// <summary>Like <see cref="Money.Of"/>.</summary>
        [AttributeUsage(AttributeTargets.All)] public class MarkAttribute : Attribute;
        public readonly struct Money
        {
            public int Value { get; init; }
            public static Money Of(int value) => new() { Value = value };
            public static Money operator +(Money a, Money b) => Of(a.Value + b.Value);
            public static Money operator -(Money a) => Of(-a.Value);
            public static implicit operator Money(int value) => Of(value);
            public static explicit operator int(Money m) => m.Value;
            public void Deconstruct(out int whole, out int rest) => (whole, rest) = (Value, 0);
        }
        public class Bag : IEnumerable<Money>, IDisposable
        {
            readonly List<Money> _items = [];
            public event Action Changed;
            public int Count;
            public Money this[int i] { get => _items[i]; set => _items[i] = value; }
            public void Add(Money m) { _items.Add(m); Count++; Changed?.Invoke(); }
            public IEnumerator<Money> GetEnumerator() => _items.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            public void Dispose() { }
            public Bag Select(Func<Money, Money> f) => this;
            public Bag Where(Func<Money, bool> f) => this;
        }
        public class Wait { public Waiter GetAwaiter() => new(); }
        public class Waiter : INotifyCompletion
        {
            public bool IsCompleted => true;
            public void GetResult() { }
            public void OnCompleted(Action a) { }
        }
        public class Base(int size) { public virtual int Size => size; }
        public class Derived(int n) : Base(n) { public override int Size => base.Size; }
        public class Third : Base { public Third() : base(3) { } public Third(int n) : this() { } }
        public static class Extensions { public static int Twice(this Money m) => m.Value * 2; }
        public class User
        {
            [Mark] readonly Money _first = 5;
            async Task RunAsync(Bag bag)
            {
                using var other = new Bag { 1, Money.Of(2) };
                using (bag) { }
                foreach (var m in bag) { var (a, b) = m; Console.WriteLine(m + -m); }
                bag[0] = bag[1];
                bag.Changed += Handle;
                bag.Count += 1;
                bag.Count = (int)_first;
                await new Wait();
                Func<int> twice = _first.Twice;
                _ = from x in bag where x.Value > 0 select x;
                _ = nameof(Bag.Dispose);
                int Local() => _first.Twice();
                Local();
            }
            void Handle() { }
        }
        """;

    // Compares every declared symbol. Roslyn also reports Dispose for variables without `using`.
    private const string Compare = """
        var index = await ReferencesAsync();
        var places = 0;
        foreach (var declared in index.Declarations.Where(d => !d.IsGenerated).Select(d => d.Name).Distinct())
        {
            var compilation = await Solution.Projects.Single().GetCompilationAsync();
            var symbol = DocumentationCommentId.GetFirstSymbolForDeclarationId(declared.Id, compilation);
            foreach (var found in await SymbolFinder.FindReferencesAsync(symbol, Solution))
            {
                if (SymbolName.Of(found.Definition) is not { } name) continue;
                var known = index.To(name).Select(r => r.Line).ToHashSet();
                foreach (var location in found.Locations)
                {
                    var line = location.Location.GetLineSpan().StartLinePosition.Line;
                    var text = location.Location.SourceTree.GetText().Lines[line].ToString();
                    if (location.IsImplicit && name.Id.EndsWith(".Dispose") && !text.Contains("using")) continue;
                    places++;
                    if (!known.Contains(line + 1)) Console.WriteLine($"missing {name} in {text}");
                }
            }
        }
        Console.WriteLine(places > 60);
        """;

    [Fact]
    public async Task It_has_every_place_that_Roslyn_finds()
    {
        await using var sandbox = await CreateAsync();

        Assert.Equal("True", (await sandbox.RunCodeAsync(Compare)).Output.Trim());
    }

    [Fact]
    public async Task It_tells_what_happens_at_a_place()
    {
        await using var sandbox = await CreateAsync();

        var answer = await sandbox.RunCodeAsync("""
            var index = await ReferencesAsync();
            async Task Show(string name) => Console.WriteLine($"{name}: {string.Join(", ", index.To(await FindAsync(name)).Where(r => r.From.Id.Contains("User")).Select(r => r.Kind).Order())}");
            await Show("Bag.Count"); await Show("Bag.Changed"); await Show("User.Handle"); await Show("Bag.Dispose"); await Show("Extensions.Twice");
            await Show("Wait.GetAwaiter"); await Show("Money.Deconstruct"); await Show("MarkAttribute");
            Console.WriteLine(string.Join(", ", index.BasesOf(SymbolName.Of(await FindAsync("Derived.Size"))!.Value)));
            Console.WriteLine(string.Join(", ", index.DerivedFrom(SymbolName.Of(await FindAsync("Base"))!.Value).Select(n => n.Id).Order()));
            index.To(await FindAsync("User.Handle"))
            """);

        Assert.Equal(
            """
            Bag.Count: Write, ReadWrite
            Bag.Changed: ReadWrite
            User.Handle: Value
            Bag.Dispose: Call, Call, Name
            Extensions.Twice: Call, Value
            Wait.GetAwaiter: Call
            Money.Deconstruct: Call
            MarkAttribute: Type
            P:Base.Size
            T:Derived, T:Third
            First.cs:52: M:User.RunAsync(Bag) passes M:User.Handle

            """,
            answer.Output,
            ignoreLineEndingDifferences: true);
    }

    [Fact]
    public async Task After_edits_and_in_a_new_daemon_it_is_the_same_as_one_made_from_nothing()
    {
        const string Print = "foreach (var line in (await ReferencesAsync()).All.Select(r => $\"{r}\").Order(StringComparer.Ordinal).Chunk(2000).Select(c => SymbolDisplay.FormatLiteral(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\\n', c)))), false))) Console.WriteLine(line);";
        await using var sandbox = await CreateAsync();
        var first = await sandbox.RunCodeAsync(Print);
        sandbox.Write("App/First.cs", Code.Replace("Handle", "Changed2", StringComparison.Ordinal));
        sandbox.Write("App/Second.cs", "class Second : Bag;");

        var updated = await sandbox.RunCodeAsync(Print);
        await sandbox.EndDaemonAsync();
        var cached = await sandbox.RunCodeAsync(Print);
        var compiled = await sandbox.RunCodeAsync("Solution.Projects.Count(p => p.TryGetCompilation(out _))");
        await sandbox.EndDaemonAsync();
        Directory.Delete(sandbox.CacheDirectory, recursive: true);
        var fresh = await sandbox.RunCodeAsync(Print);

        Assert.NotEqual(first, updated);
        Assert.Equal(fresh, updated);
        Assert.Equal(fresh, cached);
        Assert.Equal("0", compiled.Output.Trim());
    }

    private static async Task<Sandbox> CreateAsync()
    {
        var sandbox = new Sandbox();
        sandbox.Write("App/First.cs", Code);
        await sandbox.ExpectAsync("dotnet", "restore", "App");
        return sandbox;
    }
}
