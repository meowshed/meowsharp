// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MeowSharp.Daemon.Scripting;

/// <summary>Knows from which version of the code the variables of a session got their values.</summary>
internal sealed class OldValues
{
    // Stands for the version that the code has after the script changed it.
    private const int Changed = int.MaxValue;

    private readonly Dictionary<string, int> _versions = new(StringComparer.Ordinal);

    /// <summary>Follows the values through an input.</summary>
    /// <param name="model">The model of the input.</param>
    /// <param name="current">The version of the code when the input starts.</param>
    /// <returns>The variables from older code that it can read, and the version of each value that it sets.</returns>
    public (IReadOnlyList<string> Old, IReadOnlyDictionary<string, int> Set) Follow(SemanticModel model, int current)
    {
        var old = new List<string>();
        var set = new Dictionary<string, int>(StringComparer.Ordinal);
        var statements = model.SyntaxTree.GetCompilationUnitRoot().Members;
        var apply = statements.LastIndexOf(s => s.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.ValueText == nameof(ScriptGlobals.ApplyAsync)));
        for (var i = 0; i < statements.Count; i++)
        {
            // Only an assignment that always runs is certain. Its right side still reads the old value.
            var target = statements[i] is GlobalStatementSyntax
            {
                Statement: ExpressionStatementSyntax
                {
                    Expression: AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression, Left: IdentifierNameSyntax name },
                },
            } && IsVariable(name) ? name : null;

            // A value is as old as the oldest one that it is made from.
            var version = apply >= 0 && i > apply ? Changed : current;
            foreach (var read in statements[i].DescendantNodes().OfType<IdentifierNameSyntax>().Where(n => n != target && IsVariable(n)).Select(n => n.Identifier.ValueText))
            {
                if (set.TryGetValue(read, out var made))
                {
                    version = Math.Min(version, made);
                }
                else if (_versions.TryGetValue(read, out var known) && known != current)
                {
                    old.Add(read);
                    version = Math.Min(version, known);
                }
            }

            foreach (var variable in DeclaredIn(statements[i]).Concat(target is null ? [] : [target.Identifier.ValueText]))
            {
                set[variable] = version;
            }
        }

        return ([.. old.Distinct()], set);

        // A parameter or a local variable can have the same name.
        bool IsVariable(IdentifierNameSyntax name) =>
            (_versions.ContainsKey(name.Identifier.ValueText) || set.ContainsKey(name.Identifier.ValueText))
            && model.GetSymbolInfo(name).Symbol is IFieldSymbol { ContainingType.IsScriptClass: true };
    }

    /// <summary>Takes over what an input has set, once it has run.</summary>
    /// <param name="script">The compiled input.</param>
    /// <param name="set">What <see cref="Follow"/> returned.</param>
    /// <param name="version">The version of the code when the input ended.</param>
    public void Remember(INamedTypeSymbol script, IReadOnlyDictionary<string, int> set, int version)
    {
        foreach (var field in script.GetMembers().OfType<IFieldSymbol>().Where(f => f.CanBeReferencedByName))
        {
            // It hides an older variable with its name.
            _versions.Remove(field.Name);
            if (CanDescribeCode(field.Type))
            {
                _versions[field.Name] = VersionOf(set.GetValueOrDefault(field.Name, Changed));
            }
        }

        foreach (var (name, made) in set.Where(s => _versions.ContainsKey(s.Key)))
        {
            _versions[name] = VersionOf(made);
        }

        int VersionOf(int made) => made == Changed ? version : made;
    }

    private static IEnumerable<string> DeclaredIn(MemberDeclarationSyntax statement) => statement.DescendantNodes().Select(n => n switch
    {
        VariableDeclaratorSyntax variable => variable.Identifier.ValueText,
        SingleVariableDesignationSyntax variable => variable.Identifier.ValueText,
        _ => null,
    }).OfType<string>();

    // Numbers and texts would be named after every edit, and hardly ever matter.
    private static bool CanDescribeCode(ITypeSymbol type) => type.SpecialType == SpecialType.None && type.TypeKind != TypeKind.Enum;
}
