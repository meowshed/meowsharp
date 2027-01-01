// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Runtime.CompilerServices;
using MeowSharp.Daemon.References;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;

namespace MeowSharp.Daemon.Scripting;

/// <summary>Writes the result of a script for a reader who needs names and places, not type names.</summary>
/// <param name="root">The directory that paths are shown relative to.</param>
internal sealed class ResultWriter(string root)
{
    // Members carry their type, but no namespaces, which the file name mostly tells.
    private static readonly SymbolDisplayFormat SymbolFormat = SymbolDisplayFormat.CSharpShortErrorMessageFormat;

    /// <summary>Writes a sequence as one line per item, and anything else as one item.</summary>
    public void Write(object? value, TextWriter output)
    {
        if (value is IEnumerable items and not (string or SyntaxNode))
        {
            var any = false;
            foreach (var item in items)
            {
                ScriptGuard.Loop();
                any = true;
                output.WriteLine(Describe(item));
            }

            if (!any)
            {
                output.WriteLine("(empty)");
            }
        }
        else
        {
            output.WriteLine(Describe(value));
        }
    }

    /// <summary>One item as text.</summary>
    public string Describe(object? value) => value switch
    {
        null => "null",
        string text => text,
        ISymbol symbol => $"{symbol.ToDisplayString(SymbolFormat)}{At(symbol.Locations.FirstOrDefault())}",
        SyntaxNode node => $"{Place(node.GetLocation())}: {node}",
        SyntaxToken token => $"{Place(token.GetLocation())}: {token}",
        Diagnostic diagnostic =>
            $"{Place(diagnostic.Location)}: {diagnostic.Severity} {diagnostic.Id}: {diagnostic.GetMessage(null)}",
        Location location => Place(location),
        ReferenceLocation reference => Place(reference.Location),
        ReferencedSymbol referenced =>
            $"{Describe(referenced.Definition)}: {string.Join(", ", referenced.Locations.Select(l => Place(l.Location)))}",
        Reference reference => $"{Relative(reference.Path)}:{reference.Line}: {reference.From} {Verb(reference.Kind)} {reference.To}",
        CallStep { Place: { } place } call => $"{Relative(place.Path)}:{place.Line}: {call.From} {Verb(place.Kind)} {call.To}",
        CallStep { IsCertain: true } call => $"  {call.From} runs {call.To}",
        CallStep { IsLink: true } call => $"  {call.From} can lead to {call.To}",
        CallStep call => $"  {call.From} can be {call.To}",
        Declaration declaration => $"{Relative(declaration.Path)}:{declaration.Line}: {declaration.Name}",
        Document document => Relative(document.FilePath ?? document.Name),
        Project project => project.Name,
        ITuple tuple => string.Join(" | ", Enumerable.Range(0, tuple.Length).Select(i => Describe(tuple[i]))),
        IEnumerable nested => $"[{string.Join(", ", nested.Cast<object?>().Select(Describe))}]",
        _ => value.ToString() ?? "",
    };

    private static string Verb(ReferenceKind kind) => kind switch
    {
        ReferenceKind.Type => "uses type",
        ReferenceKind.Call => "calls",
        ReferenceKind.Value => "passes",
        ReferenceKind.Read => "reads",
        ReferenceKind.Write => "writes",
        ReferenceKind.ReadWrite => "reads and writes",
        _ => "names",
    };

    private string At(Location? location) => location is { IsInSource: true } ? $" at {Place(location)}" : "";

    private string Place(Location location)
    {
        var span = location.GetLineSpan();
        return span.IsValid ? $"{Relative(span.Path)}:{span.StartLinePosition.Line + 1}" : "no location";
    }

    private string Relative(string path) =>
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path[(root.Length + 1)..] : path;
}
