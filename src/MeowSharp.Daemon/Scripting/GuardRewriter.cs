// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MeowSharp.Daemon.Scripting;

/// <summary>Adds the calls to <see cref="ScriptGuard"/>. It adds no line, so that errors keep their line numbers.</summary>
/// <remarks>
/// Every way to run code again goes through a loop, a jump, or a body. All bodies are found in <see cref="Visit"/>, by
/// what they are and not by what they belong to, so that no kind of member is forgotten.
/// </remarks>
/// <param name="model">The model of the tree to rewrite.</param>
internal sealed class GuardRewriter(SemanticModel model) : CSharpSyntaxRewriter
{
    private const string Guard = "global::MeowSharp.Daemon.Scripting.ScriptGuard.";
    private static readonly StatementSyntax LoopCheck = SyntaxFactory.ParseStatement($"{Guard}Loop(); ");
    private static readonly StatementSyntax FunctionCheck = SyntaxFactory.ParseStatement($"{Guard}Function(); ");

    public override SyntaxNode? Visit(SyntaxNode? node)
    {
        // An expression tree can't have a block, and it runs no code by itself.
        switch (node)
        {
            case null:
            case LambdaExpressionSyntax lambda when IsTree(model.GetTypeInfo(lambda).ConvertedType):
                return node;
            case QueryExpressionSyntax query when MakesTrees(query):
                // Only its source is code that runs.
                return query.WithFromClause(query.FromClause.WithExpression((ExpressionSyntax)Visit(query.FromClause.Expression)!));
        }

        // The model knows only the nodes of the original tree.
        var method = MethodOf(node);
        return base.Visit(node) switch
        {
            WhileStatementSyntax n => n.WithStatement(Loop(n.Statement)),
            DoStatementSyntax n => n.WithStatement(Loop(n.Statement)),
            ForStatementSyntax n => n.WithStatement(Loop(n.Statement)),
            ForEachStatementSyntax n => n.WithStatement(Loop(n.Statement)),
            ForEachVariableStatementSyntax n => n.WithStatement(Loop(n.Statement)),
            GotoStatementSyntax n => Loop(n),
            BaseMethodDeclarationSyntax { Body: { } body } n => n.WithBody(Function(body)),
            BaseMethodDeclarationSyntax { ExpressionBody: { } arrow } n =>
                n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(Function(arrow, n.SemicolonToken, method)),
            LocalFunctionStatementSyntax { Body: { } body } n => n.WithBody(Function(body)),
            LocalFunctionStatementSyntax { ExpressionBody: { } arrow } n =>
                n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(Function(arrow, n.SemicolonToken, method)),
            AccessorDeclarationSyntax { Body: { } body } n => n.WithBody(Function(body)),
            AccessorDeclarationSyntax { ExpressionBody: { } arrow } n =>
                n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(Function(arrow, n.SemicolonToken, method)),
            PropertyDeclarationSyntax { ExpressionBody: { } arrow } n =>
                n.WithExpressionBody(null).WithSemicolonToken(default).WithAccessorList(Getter(Function(arrow, n.SemicolonToken, method))),
            IndexerDeclarationSyntax { ExpressionBody: { } arrow } n =>
                n.WithExpressionBody(null).WithSemicolonToken(default).WithAccessorList(Getter(Function(arrow, n.SemicolonToken, method))),
            AnonymousFunctionExpressionSyntax { Block: { } body } n => n.WithBlock(Function(body)),
            LambdaExpressionSyntax { ExpressionBody: { } value } n => n.WithExpressionBody(null).WithBlock(Function(value, method)),
            TypeDeclarationSyntax n => WithCheck(n),
            var n => n,
        };
    }

    private IMethodSymbol? MethodOf(SyntaxNode node) => node switch
    {
        BasePropertyDeclarationSyntax => (model.GetDeclaredSymbol(node) as IPropertySymbol)?.GetMethod,
        BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AccessorDeclarationSyntax => model.GetDeclaredSymbol(node) as IMethodSymbol,
        LambdaExpressionSyntax => model.GetSymbolInfo(node).Symbol as IMethodSymbol,
        _ => null,
    };

    /// <summary>
    /// Adds a field that is set before all others. `class A { A a = new(); }` and `class B() : A(new B())` run code
    /// again without any body.
    /// </summary>
    private static TypeDeclarationSyntax WithCheck(TypeDeclarationSyntax type)
    {
        var hasCode = type.Members.Any(m =>
                !m.Modifiers.Any(SyntaxKind.StaticKeyword) && !m.Modifiers.Any(SyntaxKind.ConstKeyword)
                && (m is PropertyDeclarationSyntax { Initializer: not null }
                    || (m is BaseFieldDeclarationSyntax field && field.Declaration.Variables.Any(v => v.Initializer is not null))))
            || type.BaseList?.Types.Any(t => t is PrimaryConstructorBaseTypeSyntax) == true;
        if (!hasCode || type is InterfaceDeclarationSyntax or StructDeclarationSyntax or RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: (int)SyntaxKind.StructKeyword })
        {
            return type;
        }

        if (type.SemicolonToken != default && type.OpenBraceToken == default)
        {
            type = type
                .WithOpenBraceToken(SyntaxFactory.Token(SyntaxKind.OpenBraceToken))
                .WithCloseBraceToken(SyntaxFactory.Token(SyntaxKind.CloseBraceToken).WithTriviaFrom(type.SemicolonToken))
                .WithSemicolonToken(default);
        }

        // The parts of a partial type each have one.
        return type.WithMembers(type.Members.Insert(0, SyntaxFactory.ParseMemberDeclaration(
            $"private readonly bool __guard{type.SpanStart} = {Guard}First(); ")!));
    }

    private static AccessorListSyntax Getter(BlockSyntax block) => SyntaxFactory.AccessorList(
        SyntaxFactory.SingletonList(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration, block)));

    private static BlockSyntax Loop(StatementSyntax body) => SyntaxFactory.Block(LoopCheck, body);

    private static BlockSyntax Function(BlockSyntax body) => body.WithStatements(body.Statements.Insert(0, FunctionCheck));

    // The line breaks around the arrow and the semicolon have to stay.
    private static BlockSyntax Function(ArrowExpressionClauseSyntax arrow, SyntaxToken semicolon, IMethodSymbol? method)
    {
        var block = Function(arrow.Expression, method);
        return block
            .WithOpenBraceToken(block.OpenBraceToken.WithTriviaFrom(arrow.ArrowToken))
            .WithCloseBraceToken(block.CloseBraceToken.WithTriviaFrom(semicolon));
    }

    private static BlockSyntax Function(ExpressionSyntax expression, IMethodSymbol? method)
    {
        var end = SyntaxFactory.Token(SyntaxKind.SemicolonToken);
        var hasValue = method is not null && !method.ReturnsVoid
            && !(method.IsAsync && method.ReturnType is INamedTypeSymbol { IsGenericType: false });
        StatementSyntax statement = expression switch
        {
            ThrowExpressionSyntax thrown => SyntaxFactory.ThrowStatement(thrown.ThrowKeyword, thrown.Expression, end),
            _ when hasValue => SyntaxFactory.ReturnStatement(
                SyntaxFactory.Token(SyntaxKind.ReturnKeyword).WithTrailingTrivia(SyntaxFactory.Space), expression, end),
            _ => SyntaxFactory.ExpressionStatement(expression, end),
        };
        return SyntaxFactory.Block(FunctionCheck, statement);
    }

    // The lambdas that a query makes have no node of their own, but the methods it calls name their types.
    private bool MakesTrees(QueryExpressionSyntax query) =>
        query.Body.Clauses.Select(c => model.GetQueryClauseInfo(c).OperationInfo.Symbol)
            .Append(model.GetSymbolInfo(query.Body.SelectOrGroup).Symbol)
            .OfType<IMethodSymbol>().Any(m => m.Parameters.Any(p => IsTree(p.Type)));

    private static bool IsTree(ITypeSymbol? type)
    {
        for (; type is not null; type = type.BaseType)
        {
            if (type is { Name: "Expression", ContainingNamespace: { Name: "Expressions", ContainingNamespace.Name: "Linq" } })
            {
                return true;
            }
        }

        return false;
    }
}
