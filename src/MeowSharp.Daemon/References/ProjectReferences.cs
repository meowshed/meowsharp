// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace MeowSharp.Daemon.References;

/// <summary>What the code of one project declares and refers to. It can be stored.</summary>
/// <param name="Names">Every name, once. The other lists refer to it by position.</param>
/// <param name="Files">Every file, once, and whether it is generated.</param>
/// <param name="Places">Five numbers for each reference: from, to, kind, file, and line.</param>
/// <param name="Declared">Three numbers for each declaration: name, file, and line.</param>
/// <param name="Bases">Two numbers for each member that overrides or implements another, and each type with a base.</param>
/// <param name="Runs">
/// Two numbers for each member whose use runs another without a word of it in the code: a constructor runs initializers
/// and the constructor of the base class, and the first use of a type runs its static constructor.
/// </param>
internal sealed record ProjectReferences(
    IReadOnlyList<SymbolName> Names,
    IReadOnlyList<ProjectFile> Files,
    int[] Places,
    int[] Declared,
    int[] Bases,
    int[] Runs)
{
    private readonly Lazy<Lookups> _lookups = new(() => new Lookups(Names, Places, Bases, Runs));

    /// <summary>The name of the project, which isn't stored.</summary>
    [JsonIgnore]
    public string Project { get; init; } = "";

    [JsonIgnore]
    public int Count => Places.Length / 5;

    public IEnumerable<Reference> All => Enumerable.Range(0, Count).Select(At);

    public IEnumerable<Declaration> Declarations => Enumerable.Range(0, Declared.Length / 3).Select(i =>
    {
        var file = Files[Declared[(i * 3) + 1]];
        return new Declaration(Names[Declared[i * 3]], file.Path, Declared[(i * 3) + 2], Project, file.IsGenerated);
    });

    public IEnumerable<Reference> To(SymbolName name) => Find(_lookups.Value.To, name).Select(At);

    public IEnumerable<Reference> From(SymbolName name) => Find(_lookups.Value.From, name).Select(At);

    public IEnumerable<SymbolName> BasesOf(SymbolName name) => Find(_lookups.Value.Up, name).Select(i => Names[i]);

    public IEnumerable<SymbolName> DerivedFrom(SymbolName name) => Find(_lookups.Value.Down, name).Select(i => Names[i]);

    public IEnumerable<SymbolName> RunBy(SymbolName name) => Find(_lookups.Value.Runs, name).Select(i => Names[i]);

    public IEnumerable<SymbolName> Running(SymbolName name) => Find(_lookups.Value.Running, name).Select(i => Names[i]);

    private IEnumerable<int> Find(ILookup<int, int> lookup, SymbolName name) =>
        _lookups.Value.Positions.TryGetValue(name, out var position) ? lookup[position] : [];

    private Reference At(int index)
    {
        var place = Places.AsSpan(index * 5, 5);
        var file = Files[place[3]];
        return new Reference(Names[place[0]], Names[place[1]], (ReferenceKind)place[2], file.Path, place[4], Project, file.IsGenerated);
    }

    // Made when something first asks for it, because many questions only go through all references.
    private sealed class Lookups(IReadOnlyList<SymbolName> names, int[] places, int[] bases, int[] runs)
    {
        public Dictionary<SymbolName, int> Positions { get; } = names.Index().ToDictionary(n => n.Item, n => n.Index);

        public ILookup<int, int> From { get; } = Enumerable.Range(0, places.Length / 5).ToLookup(i => places[i * 5]);

        public ILookup<int, int> To { get; } = Enumerable.Range(0, places.Length / 5).ToLookup(i => places[(i * 5) + 1]);

        public ILookup<int, int> Up { get; } = Enumerable.Range(0, bases.Length / 2).ToLookup(i => bases[i * 2], i => bases[(i * 2) + 1]);

        public ILookup<int, int> Down { get; } = Enumerable.Range(0, bases.Length / 2).ToLookup(i => bases[(i * 2) + 1], i => bases[i * 2]);

        public ILookup<int, int> Runs { get; } = Enumerable.Range(0, runs.Length / 2).ToLookup(i => runs[i * 2], i => runs[(i * 2) + 1]);

        public ILookup<int, int> Running { get; } = Enumerable.Range(0, runs.Length / 2).ToLookup(i => runs[(i * 2) + 1], i => runs[i * 2]);
    }
}

/// <summary>A file with references.</summary>
internal readonly record struct ProjectFile(string Path, bool IsGenerated);
