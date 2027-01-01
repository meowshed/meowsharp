// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;

namespace MeowSharp.Daemon.References;

/// <summary>Names a type or member across projects and loads.</summary>
/// <param name="Assembly">The name of the assembly that declares it.</param>
/// <param name="Id">Its ID as in documentation comments, such as `M:App.Order.Submit(System.String)`.</param>
public readonly record struct SymbolName(string Assembly, string Id)
{
    /// <summary>The name of a type or member, or null for a symbol that has none, such as a local variable.</summary>
    /// <param name="symbol">The symbol. Of a constructed generic, this names the definition.</param>
    public static SymbolName? Of(ISymbol? symbol)
    {
        symbol = symbol is IMethodSymbol { ReducedFrom: { } extension } ? extension : symbol;
        return symbol is INamedTypeSymbol or IMethodSymbol { MethodKind: not (MethodKind.LocalFunction or MethodKind.AnonymousFunction) }
                or IPropertySymbol or IFieldSymbol or IEventSymbol
            && symbol.ContainingAssembly is { } assembly
            && symbol.OriginalDefinition.GetDocumentationCommentId() is { } id
                ? new SymbolName(assembly.Name, id)
                : null;
    }

    /// <inheritdoc/>
    public override string ToString() => Id;
}

/// <summary>How code refers to something.</summary>
public enum ReferenceKind
{
    /// <summary>It names a type.</summary>
    Type,

    /// <summary>It calls a method, an operator, or a constructor.</summary>
    Call,

    /// <summary>It uses a method as a value, such as a delegate.</summary>
    Value,

    /// <summary>It reads a property, a field, or an event.</summary>
    Read,

    /// <summary>It writes a property, a field, or an event.</summary>
    Write,

    /// <summary>It reads and writes, as `+=`, `++`, and `ref` do.</summary>
    ReadWrite,

    /// <summary>Only the name matters, in `nameof` or in a documentation comment.</summary>
    Name,
}

/// <summary>One place in the code that refers to a type or member.</summary>
/// <param name="From">The member or type around the place. Its ID is empty for an attribute of the assembly.</param>
/// <param name="To">What it refers to.</param>
/// <param name="Kind">How.</param>
/// <param name="Path">The full path of the file.</param>
/// <param name="Line">The line, from 1.</param>
/// <param name="Project">The name of the project.</param>
/// <param name="IsGenerated">Whether a source generator or the build made the file.</param>
public sealed record Reference(
    SymbolName From, SymbolName To, ReferenceKind Kind, string Path, int Line, string Project, bool IsGenerated);

/// <summary>One place where a type or member is declared.</summary>
/// <param name="Name">The type or member.</param>
/// <param name="Path">The full path of the file.</param>
/// <param name="Line">The line, from 1.</param>
/// <param name="Project">The name of the project.</param>
/// <param name="IsGenerated">Whether a source generator or the build made the file.</param>
public sealed record Declaration(SymbolName Name, string Path, int Line, string Project, bool IsGenerated);
