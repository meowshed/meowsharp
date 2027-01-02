// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using MeowSharp.Daemon.Caching;
using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon.References;

/// <summary>Who refers to what in a whole solution. It describes one state of the code and never changes.</summary>
/// <remarks>
/// It consists of one part for each project. A part stays as long as the project and all that it depends on stay the
/// same, in memory and on disk, so an edit costs only the parts that it can change.
/// </remarks>
public sealed class ReferenceIndex
{
    private static readonly ConditionalWeakTable<Compilation, ProjectReferences> Compiled = [];
    private static readonly ConcurrentDictionary<string, WeakReference<ProjectReferences>> Named = new(StringComparer.Ordinal);

    private readonly IReadOnlyList<ProjectReferences> _projects;

    private ReferenceIndex(IReadOnlyList<ProjectReferences> projects) => _projects = projects;

    /// <summary>How many references there are. A place counts once for each target framework that compiles it.</summary>
    public int Count => _projects.Sum(p => p.Count);

    /// <summary>Every reference.</summary>
    public IEnumerable<Reference> All => _projects.SelectMany(p => p.All);

    /// <summary>Every type and member that the code declares. A partial one is there once for each part.</summary>
    public IEnumerable<Declaration> Declarations => _projects.SelectMany(p => p.Declarations);

    /// <summary>The places that refer to a type or member itself, and not to one that it overrides or implements.</summary>
    /// <param name="symbol">The type or member.</param>
    public IReadOnlyList<Reference> To(ISymbol symbol) => SymbolName.Of(symbol) is { } name ? To(name) : [];

    /// <summary>The same by name.</summary>
    /// <param name="name">The type or member.</param>
    public IReadOnlyList<Reference> To(SymbolName name) => [.. _projects.SelectMany(p => p.To(name)).Distinct()];

    /// <summary>What a type or member refers to. What a type refers to doesn't include its members.</summary>
    /// <param name="symbol">The type or member.</param>
    public IReadOnlyList<Reference> From(ISymbol symbol) => SymbolName.Of(symbol) is { } name ? From(name) : [];

    /// <summary>The same by name.</summary>
    /// <param name="name">The type or member.</param>
    public IReadOnlyList<Reference> From(SymbolName name) => [.. _projects.SelectMany(p => p.From(name)).Distinct()];

    /// <summary>What a member overrides or implements, or the base class and interfaces of a type, one step up.</summary>
    /// <param name="name">The type or member.</param>
    public IReadOnlyList<SymbolName> BasesOf(SymbolName name) => [.. _projects.SelectMany(p => p.BasesOf(name)).Distinct()];

    /// <summary>What overrides or implements a member, or derives from a type, one step down.</summary>
    /// <param name="name">The type or member.</param>
    public IReadOnlyList<SymbolName> DerivedFrom(SymbolName name) => [.. _projects.SelectMany(p => p.DerivedFrom(name)).Distinct()];

    /// <summary>What the use of a member runs without a word of it in the code, such as initializers.</summary>
    /// <param name="name">The member.</param>
    internal IReadOnlyList<SymbolName> RunBy(SymbolName name) => [.. _projects.SelectMany(p => p.RunBy(name)).Distinct()];

    /// <summary>The members whose use runs another one in this way.</summary>
    /// <param name="name">The member that runs.</param>
    internal IReadOnlyList<SymbolName> Running(SymbolName name) => [.. _projects.SelectMany(p => p.Running(name)).Distinct()];

    /// <inheritdoc/>
    public override string ToString() => $"{Count} references in {_projects.Count} projects";

    internal static async Task<ReferenceIndex> CreateAsync(Solution solution, CancellationToken cancellationToken)
    {
        var fingerprints = new ProjectFingerprints();
        var projects = solution.Projects.Where(p => p.Language == LanguageNames.CSharp);
        return new ReferenceIndex(await Task.WhenAll(
            projects.Select(p => Task.Run(() => GetAsync(p, fingerprints, cancellationToken), cancellationToken))).ConfigureAwait(false));
    }

    private static async Task<ProjectReferences> GetAsync(Project project, ProjectFingerprints fingerprints, CancellationToken cancellationToken)
    {
        if (project.TryGetCompilation(out var ready) && Compiled.TryGetValue(ready, out var known))
        {
            return known;
        }

        var name = await fingerprints.GetAsync(project, cancellationToken).ConfigureAwait(false);
        var key = name is null ? null : DiskCache.Key("references", name);
        if (key is not null)
        {
            if (Named.TryGetValue(key, out var weak) && weak.TryGetTarget(out var named))
            {
                return named;
            }

            if (DiskCache.Read<ProjectReferences>(key) is { } saved)
            {
                saved = saved with { Project = project.Name };
                Named[key] = new WeakReference<ProjectReferences>(saved);
                return saved;
            }
        }

        var references = await ReferenceReader.ReadAsync(project, cancellationToken).ConfigureAwait(false);
        if (await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is { } compilation)
        {
            Compiled.AddOrUpdate(compilation, references);
        }

        if (key is not null)
        {
            Named[key] = new WeakReference<ProjectReferences>(references);
            DiskCache.Write(key, references);
        }

        return references;
    }
}
