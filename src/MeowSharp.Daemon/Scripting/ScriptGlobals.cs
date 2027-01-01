// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Collections.Immutable;
using MeowSharp.Daemon.Changes;
using MeowSharp.Daemon.References;
using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon.Scripting;

/// <summary>What a script can use by name, besides Roslyn and .NET.</summary>
public sealed class ScriptGlobals
{
    private readonly ConcurrentQueue<string> _notes = [];
    private readonly ConcurrentBag<WeakReference<CallGraph>> _graphs = [];

    /// <summary>The code as it is on disk when the run begins, or after the last <see cref="ApplyAsync"/>.</summary>
    public Solution Solution { get; internal set; } = null!;

    /// <summary>The directory of the solution file.</summary>
    public string Root { get; internal set; } = "";

    /// <summary>Is cancelled when the time is up or the client has gone. Pass it to Roslyn's methods.</summary>
    public CancellationToken Cancellation { get; internal set; }

    /// <summary>Reads the code from disk again.</summary>
    internal Func<CancellationToken, Task<Solution>> Reload { get; set; } = _ => throw new InvalidOperationException();

    /// <summary>What a build reports besides the diagnostics in source files.</summary>
    internal IEnumerable<string> BuildMessages { get; set; } = [];

    /// <summary>The files of the projects that a build of the solution leaves out.</summary>
    internal IReadOnlySet<string> NotBuilt { get; set; } = new HashSet<string>();

    /// <summary>
    /// The errors and warnings that a build reports in source files, with the settings, analyzers, and generators of
    /// each project. Projects that the solution leaves out of its build are left out here too.
    /// </summary>
    /// <param name="solution">A changed solution, or null for the code on disk.</param>
    /// <param name="minimum">The lowest severity to include.</param>
    public async Task<ImmutableArray<Diagnostic>> DiagnosticsAsync(
        Solution? solution = null, DiagnosticSeverity minimum = DiagnosticSeverity.Warning)
    {
        solution ??= Solution;
        var built = solution.Projects.Where(p => p.FilePath is null || !NotBuilt.Contains(p.FilePath));
        return await DiagnosticsAsync(built, solution, minimum).ConfigureAwait(false);
    }

    /// <summary>The same for one project.</summary>
    /// <param name="project">The project.</param>
    /// <param name="minimum">The lowest severity to include.</param>
    public async Task<ImmutableArray<Diagnostic>> DiagnosticsAsync(
        Project project, DiagnosticSeverity minimum = DiagnosticSeverity.Warning)
    {
        ArgumentNullException.ThrowIfNull(project);
        return await DiagnosticsAsync([project], project.Solution, minimum).ConfigureAwait(false);
    }

    /// <summary>What a changed solution would do to the files and the diagnostics. It writes nothing.</summary>
    /// <param name="changed">A solution made from <see cref="Solution"/>.</param>
    public async Task<ChangeReport> DiffAsync(Solution changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var complete = await SolutionEdits.CompleteAsync(changed, Cancellation).ConfigureAwait(false);
        return await DiffAsync(SnapshotMarker.OriginOf(changed), complete).ConfigureAwait(false);
    }

    /// <summary>What differs between two solutions, such as one from an earlier input and <see cref="Solution"/>.</summary>
    /// <param name="before">The older one.</param>
    /// <param name="after">The newer one.</param>
    public async Task<ChangeReport> DiffAsync(Solution before, Solution after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return await SolutionEdits.CompareAsync(Root, before, after, written: false, Cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a changed solution to the files, all or none, and says what changed. It refuses when one of the files has
    /// changed on disk since the solution was read. Afterwards, <see cref="Solution"/> has the new code.
    /// </summary>
    /// <param name="changed">A solution made from <see cref="Solution"/>.</param>
    public async Task<ChangeReport> ApplyAsync(Solution changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var report = await SolutionEdits.WriteAsync(Root, changed, Cancellation).ConfigureAwait(false);
        Solution = await Reload(Cancellation).ConfigureAwait(false);
        return report;
    }

    /// <summary>The type or member with a name such as `Order`, `Order.Submit`, or `Order.Submit(string)`.</summary>
    /// <param name="name">The name. When it doesn't fit exactly one, the error lists those that exist.</param>
    /// <param name="solution">Where to look, or null for <see cref="Solution"/>.</param>
    public Task<ISymbol> FindAsync(string name, Solution? solution = null) => In(solution).FindAsync(name);

    /// <summary>The code of a type, a member, or a file, with its place.</summary>
    /// <param name="name">A name as for <see cref="FindAsync"/>, or the path of a file.</param>
    /// <param name="solution">Where to look, or null for <see cref="Solution"/>.</param>
    public Task<string> SourceAsync(string name, Solution? solution = null) => In(solution).SourceAsync(name);

    /// <summary>A solution with a text replaced that is in the code of a name exactly once.</summary>
    /// <param name="name">A name as for <see cref="FindAsync"/>, or the path of a file.</param>
    /// <param name="old">The old text.</param>
    /// <param name="new">The new text.</param>
    /// <param name="solution">The solution to change, or null for <see cref="Solution"/>.</param>
    public Task<Solution> ReplaceAsync(string name, string old, string @new, Solution? solution = null)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(@new);
        return In(solution).ReplaceAsync(name, old, @new);
    }

    /// <summary>A solution with the whole declaration of a name replaced, including its comments and attributes.</summary>
    /// <param name="name">A name as for <see cref="FindAsync"/>.</param>
    /// <param name="code">The new code with its indentation, or nothing to remove the declaration.</param>
    /// <param name="solution">The solution to change, or null for <see cref="Solution"/>.</param>
    public Task<Solution> RewriteAsync(string name, string code, Solution? solution = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        return In(solution).RewriteAsync(name, code);
    }

    /// <summary>A solution with a new file.</summary>
    /// <param name="file">The path, relative to <see cref="Root"/>.</param>
    /// <param name="text">The content.</param>
    /// <param name="solution">The solution to change, or null for <see cref="Solution"/>.</param>
    public Solution AddFile(string file, string text, Solution? solution = null) => In(solution).AddFile(file, text);

    /// <summary>
    /// Who refers to what in the whole solution, with generated code. The first call reads all code. Later calls read
    /// only what an edit can have changed.
    /// </summary>
    /// <param name="solution">A changed solution, or null for the code on disk.</param>
    public Task<ReferenceIndex> ReferencesAsync(Solution? solution = null) =>
        ReferenceIndex.CreateAsync(solution ?? Solution, Cancellation);

    /// <summary>
    /// Which member calls which, also through interfaces and overrides. A note says which members it didn't follow.
    /// </summary>
    /// <param name="maxTargets">Don't go from a member to what overrides or implements it when there are more than this.</param>
    /// <param name="where">Which places count, such as those outside of tests. Null is all.</param>
    /// <param name="links">Further steps that are possible, such as those of a framework.</param>
    /// <param name="solution">A changed solution, or null for the code on disk.</param>
    public async Task<CallGraph> CallsAsync(
        int maxTargets = 20,
        Func<Reference, bool>? where = null,
        IEnumerable<(SymbolName From, SymbolName To)>? links = null,
        Solution? solution = null)
    {
        var graph = new CallGraph(await ReferencesAsync(solution).ConfigureAwait(false), maxTargets, where, links);
        _graphs.Add(new WeakReference<CallGraph>(graph));
        return graph;
    }

    /// <summary>The name of a type or member for the index of references and the call graph.</summary>
    /// <param name="name">A name as for <see cref="FindAsync"/>.</param>
    /// <param name="solution">Where to look, or null for <see cref="Solution"/>.</param>
    public async Task<SymbolName> NameAsync(string name, Solution? solution = null) =>
        SymbolName.Of(await FindAsync(name, solution).ConfigureAwait(false)) ?? throw new ArgumentException($"{name} has no name outside its member.");

    private NamedCode In(Solution? solution) => new(solution ?? Solution, Root, Cancellation);

    /// <summary>What the calls of this run have to tell the reader. Taking it empties it.</summary>
    internal IEnumerable<string> TakeNotes()
    {
        foreach (var weak in _graphs)
        {
            if (weak.TryGetTarget(out var graph) && graph.TakeLeftOut() is { Count: > 0 } leftOut)
            {
                var largest = leftOut.OrderByDescending(l => l.Targets).Take(3).Select(l => $"{l.Member} ({l.Targets})");
                var more = leftOut.Count > 3 ? ", ..." : "";
                _notes.Enqueue($"LEFT OUT: the call graph didn't follow {leftOut.Count} member(s) with too many implementations: {string.Join(", ", largest)}{more}.");
            }
        }

        List<string> notes = [.. _notes.Distinct()];
        _notes.Clear();
        return notes;
    }

    private async Task<ImmutableArray<Diagnostic>> DiagnosticsAsync(
        IEnumerable<Project> projects, Solution solution, DiagnosticSeverity minimum)
    {
        var diagnostics = await BuildDiagnostics.GetAsync(projects, minimum, Cancellation).ConfigureAwait(false);
        foreach (var message in BuildMessages.Concat(BuildDiagnostics.FindOldAnalyzers(solution)))
        {
            _notes.Enqueue($"BUILD: {message}");
        }

        return diagnostics;
    }
}
