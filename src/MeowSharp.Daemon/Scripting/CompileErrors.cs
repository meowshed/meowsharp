// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MeowSharp.Daemon.Scripting;

/// <summary>Explains why a script doesn't compile, with what would.</summary>
internal static class CompileErrors
{
    // One mistake often causes many errors, and the first ones say the most.
    private const int MaxErrors = 8;
    private const int MaxSuggestions = 8;

    private static readonly SymbolDisplayFormat Signature = SymbolDisplayFormat.MinimallyQualifiedFormat;

    /// <summary>The text for the errors among the diagnostics, or null when there are none.</summary>
    public static string? Describe(SemanticModel model, IEnumerable<Diagnostic> diagnostics)
    {
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).OrderBy(d => d.Location.SourceSpan.Start).ToList();
        if (errors.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder();
        var lines = model.SyntaxTree.GetText().Lines;
        foreach (var error in errors.Take(MaxErrors))
        {
            var line = error.Location.GetLineSpan().StartLinePosition.Line;
            text.Append(null, $"line {line + 1}: {error.Id}: {error.GetMessage(null)}\n");
            if (error.Location.IsInSource)
            {
                text.Append(null, $"    {lines[line].ToString().Trim()}\n");
                foreach (var suggestion in Suggest(model, error))
                {
                    text.Append(null, $"  has: {suggestion}\n");
                }
            }
        }

        if (errors.Count > MaxErrors)
        {
            text.Append(null, $"and {errors.Count - MaxErrors} more error(s)\n");
        }

        return text.ToString();
    }

    private static IEnumerable<string> Suggest(SemanticModel model, Diagnostic error)
    {
        var node = model.SyntaxTree.GetRoot().FindNode(error.Location.SourceSpan, getInnermostNodeForTie: true);

        // The name isn't a member: show the members with the most similar names. After `?.`, the error is at the dot too.
        if (error.Id is "CS1061" or "CS0117" && ((node as MemberBindingExpressionSyntax)?.Name ?? node as SimpleNameSyntax) is { } name)
        {
            var receiver = name.Parent switch
            {
                MemberAccessExpressionSyntax access => access.Expression,
                MemberBindingExpressionSyntax binding => (binding.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>())?.Expression,
                _ => null,
            };
            var type = receiver is null ? null : model.GetTypeInfo(receiver).Type ?? model.GetSymbolInfo(receiver).Symbol as ITypeSymbol;
            return type is null ? [] : model.LookupSymbols(name.SpanStart, type, includeReducedExtensionMethods: true)
                .Where(s => s.CanBeReferencedByName)
                .GroupBy(s => s.Name)
                .MostSimilar(name.Identifier.ValueText, g => g.Key)
                .Select(g => g.First().ToDisplayString(Signature));
        }

        // The arguments don't fit: show the overloads.
        var call = node.FirstAncestorOrSelf<SyntaxNode>(n => n is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax);
        return error.Id is "CS1501" or "CS1503" or "CS7036" or "CS1739" or "CS1729" or "CS0411" or "CS1502" && call is not null
            ? model.GetMemberGroup(call is InvocationExpressionSyntax i ? i.Expression : call)
                .Concat(model.GetSymbolInfo(call).CandidateSymbols)
                .Distinct(SymbolEqualityComparer.Default)
                .Take(MaxSuggestions)
                .Select(s => s!.ToDisplayString(Signature))
            : [];
    }
}
