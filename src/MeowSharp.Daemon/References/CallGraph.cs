// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;

namespace MeowSharp.Daemon.References;

/// <summary>One step from a member to another whose code runs then, or can run.</summary>
/// <param name="From">The member that calls.</param>
/// <param name="To">The member that is called.</param>
/// <param name="IsCertain">
/// Whether the code says so. It is only possible that a call of an interface or virtual member runs this
/// implementation, and that a method used as a value is ever called.
/// </param>
/// <param name="Place">The place in the code, or null when no single place says so.</param>
/// <param name="IsLink">Whether the script added this step to the graph.</param>
public sealed record CallStep(SymbolName From, SymbolName To, bool IsCertain, Reference? Place, bool IsLink = false);

/// <summary>Which member calls which, also through interfaces and overrides.</summary>
/// <remarks>
/// Code in a lambda or a local function counts as code of the member around it. The initializer of a field counts as
/// called by each constructor of its type. What the framework and reflection call isn't known, and a
/// script can add it.
/// </remarks>
public sealed class CallGraph
{
    private readonly ReferenceIndex _index;
    private readonly int _maxTargets;
    private readonly Func<Reference, bool> _where;
    private readonly ConcurrentDictionary<SymbolName, int> _leftOut = [];
    private readonly ConcurrentDictionary<SymbolName, int> _newlyLeftOut = [];
    private readonly ILookup<SymbolName, CallStep> _linksFrom;
    private readonly ILookup<SymbolName, CallStep> _linksTo;
    private readonly Lazy<ILookup<SymbolName, SymbolName>> _fields;
    private readonly Lazy<ILookup<SymbolName, SymbolName>> _constructors;

    internal CallGraph(
        ReferenceIndex index, int maxTargets, Func<Reference, bool>? where, IEnumerable<(SymbolName From, SymbolName To)>? links)
    {
        List<CallStep> added = [.. (links ?? []).Distinct().Select(link => new CallStep(link.From, link.To, false, null, IsLink: true))];
        _linksFrom = added.ToLookup(s => s.From);
        _linksTo = added.ToLookup(s => s.To);
        _index = index;
        _maxTargets = maxTargets;
        _where = where ?? (_ => true);
        _fields = new(() => index.Declarations.Select(d => d.Name).Where(n => n.Id.StartsWith("F:", StringComparison.Ordinal)).Distinct().ToLookup(TypeOf));
        _constructors = new(() => index.All.Select(r => r.To).Concat(index.Declarations.Select(d => d.Name)).Where(IsConstructor).Distinct().ToLookup(TypeOf));
    }

    /// <summary>
    /// The members that questions to this graph met and didn't follow, because more than the allowed number of members
    /// override or implement them, with that number.
    /// </summary>
    public IReadOnlyDictionary<SymbolName, int> LeftOut => _leftOut;

    /// <summary>What a member calls, and what can run in its place.</summary>
    /// <param name="member">The name of the member.</param>
    public IEnumerable<CallStep> CalleesOf(SymbolName member)
    {
        var calls = _index.From(member).Where(IsCall).Where(_where).Select(r => new CallStep(member, r.To, r.Kind != ReferenceKind.Value, r));
        var targets = TargetsOf(member).Select(t => new CallStep(member, t, false, null));
        var fields = IsConstructor(member) ? _fields.Value[TypeOf(member)].Select(f => new CallStep(member, f, true, null)) : [];
        return calls.Concat(targets).Concat(fields).Concat(_linksFrom[member]);
    }

    /// <summary>What calls a member, and what it can run in the place of.</summary>
    /// <param name="member">The name of the member.</param>
    public IEnumerable<CallStep> CallersOf(SymbolName member)
    {
        var calls = _index.To(member).Where(IsCall).Where(_where).Select(r => new CallStep(r.From, member, r.Kind != ReferenceKind.Value, r));
        var origins = _index.BasesOf(member).Where(b => TargetsOf(b).Count > 0).Select(b => new CallStep(b, member, false, null));
        var constructors = member.Id.StartsWith("F:", StringComparison.Ordinal)
            ? _constructors.Value[TypeOf(member)].Select(c => new CallStep(c, member, true, null))
            : [];
        return calls.Concat(origins).Concat(constructors).Concat(_linksTo[member]);
    }

    /// <summary>The shortest way from a member to another, or an empty list when there is none.</summary>
    /// <param name="from">Where to start.</param>
    /// <param name="to">Where to end.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public IReadOnlyList<CallStep> Path(SymbolName from, SymbolName to, CancellationToken cancellationToken = default) =>
        Path(from, name => name == to, cancellationToken);

    /// <summary>The shortest way from a member to the nearest one that fits.</summary>
    /// <param name="from">Where to start.</param>
    /// <param name="isEnd">Whether the search ends at a member.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public IReadOnlyList<CallStep> Path(SymbolName from, Func<SymbolName, bool> isEnd, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isEnd);
        var steps = new Dictionary<SymbolName, CallStep>();
        foreach (var call in Search(from, CalleesOf, c => c.To, cancellationToken))
        {
            steps.Add(call.To, call);
            if (isEnd(call.To))
            {
                var way = new List<CallStep> { call };
                while (way[^1].From != from)
                {
                    way.Add(steps[way[^1].From]);
                }

                way.Reverse();
                return way;
            }
        }

        return [];
    }

    /// <summary>All that a member reaches, directly or not, with the step that reaches it first. The nearest come first.</summary>
    /// <param name="from">Where to start. It is there itself only when it can call itself.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public IReadOnlyList<CallStep> ReachedFrom(SymbolName from, CancellationToken cancellationToken = default) =>
        [.. Search(from, CalleesOf, c => c.To, cancellationToken)];

    /// <summary>All that reaches a member, directly or not, with the first step of a shortest way. The nearest come first.</summary>
    /// <param name="to">Where to end. It is there itself only when it can call itself.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public IReadOnlyList<CallStep> Reaching(SymbolName to, CancellationToken cancellationToken = default) =>
        [.. Search(to, CallersOf, c => c.From, cancellationToken)];

    /// <summary>What was left out since the last time this was asked.</summary>
    internal IReadOnlyList<(SymbolName Member, int Targets)> TakeLeftOut()
    {
        var taken = _newlyLeftOut.Select(l => (l.Key, l.Value)).ToList();
        _newlyLeftOut.Clear();
        return taken;
    }

    private static IEnumerable<CallStep> Search(
        SymbolName start, Func<SymbolName, IEnumerable<CallStep>> next, Func<CallStep, SymbolName> end, CancellationToken cancellationToken)
    {
        var seen = new HashSet<SymbolName>();
        var pending = new Queue<SymbolName>([start]);
        while (pending.TryDequeue(out var member))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var call in next(member))
            {
                var found = end(call);
                if (found.Id.Length > 0 && seen.Add(found))
                {
                    yield return call;
                    if (found != start)
                    {
                        pending.Enqueue(found);
                    }
                }
            }
        }
    }

    private IReadOnlyList<SymbolName> TargetsOf(SymbolName member)
    {
        if (member.Id.StartsWith("T:", StringComparison.Ordinal))
        {
            return [];
        }

        var targets = _index.DerivedFrom(member);
        if (targets.Count <= _maxTargets)
        {
            return targets;
        }

        _leftOut[member] = _newlyLeftOut[member] = targets.Count;
        return [];
    }

    // A property has code, and a field has none.
    private static bool IsCall(Reference reference) =>
        reference.Kind is not (ReferenceKind.Type or ReferenceKind.Name) && (reference.To.Id[0] is 'M' or 'P' or 'E');

    private static bool IsConstructor(SymbolName name) =>
        name.Id.Contains(".#ctor", StringComparison.Ordinal) || name.Id.Contains(".#cctor", StringComparison.Ordinal);

    private static SymbolName TypeOf(SymbolName member)
    {
        var end = member.Id.IndexOf('(', StringComparison.Ordinal);
        var name = end < 0 ? member.Id : member.Id[..end];
        return new SymbolName(member.Assembly, $"T:{name[2..Math.Max(2, name.LastIndexOf('.'))]}");
    }
}
