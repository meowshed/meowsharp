// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MeowSharp.Daemon.Scripting;

/// <summary>Adds the calls to <see cref="ScriptGuard"/>. It adds no line, so that errors keep their line numbers.</summary>
/// <param name="model">The model of the tree to rewrite.</param>
internal sealed class GuardRewriter(SemanticModel model) : CSharpSyntaxRewriter
{
    private const string Guard = "global::MeowSharp.Daemon.Scripting.ScriptGuard.";
    private static readonly StatementSyntax LoopCheck = SyntaxFactory.ParseStatement($"{Guard}Loop(); ");
    private static readonly StatementSyntax FunctionCheck = SyntaxFactory.ParseStatement($"{Guard}Function(); ");

    public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node) =>
        base.VisitWhileStatement(node) is WhileStatementSyntax n ? n.WithStatement(Loop(n.Statement)) : null;

    public override SyntaxNode? VisitDoStatement(DoStatementSyntax node) =>
        base.VisitDoStatement(node) is DoStatementSyntax n ? n.WithStatement(Loop(n.Statement)) : null;

    public override SyntaxNode? VisitForStatement(ForStatementSyntax node) =>
        base.VisitForStatement(node) is ForStatementSyntax n ? n.WithStatement(Loop(n.Statement)) : null;

    public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node) =>
        base.VisitForEachStatement(node) is ForEachStatementSyntax n ? n.WithStatement(Loop(n.Statement)) : null;

    public override SyntaxNode? VisitForEachVariableStatement(ForEachVariableStatementSyntax node) =>
        base.VisitForEachVariableStatement(node) is ForEachVariableStatementSyntax n
            ? n.WithStatement(Loop(n.Statement))
            : null;

    public override SyntaxNode? VisitGotoStatement(GotoStatementSyntax node) =>
        node.IsKind(SyntaxKind.GotoStatement) ? Loop(node) : node;

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        var symbol = model.GetDeclaredSymbol(node);
        var n = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
        return n switch
        {
            { Body: { } body } => n.WithBody(Function(body)),
            { ExpressionBody: { } arrow } when Block(arrow.Expression, symbol) is { } block =>
                n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block),
            _ => n,
        };
    }

    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
    {
        var symbol = model.GetDeclaredSymbol(node) as IMethodSymbol;
        var n = (LocalFunctionStatementSyntax)base.VisitLocalFunctionStatement(node)!;
        return n switch
        {
            { Body: { } body } => n.WithBody(Function(body)),
            { ExpressionBody: { } arrow } when Block(arrow.Expression, symbol) is { } block =>
                n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block),
            _ => n,
        };
    }

    public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
    {
        var symbol = model.GetDeclaredSymbol(node);
        var n = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node)!;
        return Body(n, symbol) is { } block ? n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block) : n;
    }

    public override SyntaxNode? VisitOperatorDeclaration(OperatorDeclarationSyntax node)
    {
        var symbol = model.GetDeclaredSymbol(node);
        var n = (OperatorDeclarationSyntax)base.VisitOperatorDeclaration(node)!;
        return Body(n, symbol) is { } block ? n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block) : n;
    }

    public override SyntaxNode? VisitConversionOperatorDeclaration(ConversionOperatorDeclarationSyntax node)
    {
        var symbol = model.GetDeclaredSymbol(node);
        var n = (ConversionOperatorDeclarationSyntax)base.VisitConversionOperatorDeclaration(node)!;
        return Body(n, symbol) is { } block ? n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block) : n;
    }

    public override SyntaxNode? VisitAccessorDeclaration(AccessorDeclarationSyntax node)
    {
        var symbol = model.GetDeclaredSymbol(node);
        var n = (AccessorDeclarationSyntax)base.VisitAccessorDeclaration(node)!;
        var block = n.Body is { } body ? Function(body) : n.ExpressionBody is { } arrow ? Block(arrow.Expression, symbol) : null;
        return block is null ? n : n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block);
    }

    public override SyntaxNode? VisitPropertyDeclaration(PropertyDeclarationSyntax node)
    {
        var symbol = model.GetDeclaredSymbol(node)?.GetMethod;
        var n = (PropertyDeclarationSyntax)base.VisitPropertyDeclaration(node)!;
        return n.ExpressionBody is { } arrow && Block(arrow.Expression, symbol) is { } block
            ? n.WithExpressionBody(null).WithSemicolonToken(default).WithAccessorList(Getter(block))
            : n;
    }

    public override SyntaxNode? VisitIndexerDeclaration(IndexerDeclarationSyntax node)
    {
        var symbol = model.GetDeclaredSymbol(node)?.GetMethod;
        var n = (IndexerDeclarationSyntax)base.VisitIndexerDeclaration(node)!;
        return n.ExpressionBody is { } arrow && Block(arrow.Expression, symbol) is { } block
            ? n.WithExpressionBody(null).WithSemicolonToken(default).WithAccessorList(Getter(block))
            : n;
    }

    public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax node)
    {
        var guarded = CanHaveBlock(node);
        var symbol = model.GetSymbolInfo(node).Symbol as IMethodSymbol;
        var n = (SimpleLambdaExpressionSyntax)base.VisitSimpleLambdaExpression(node)!;
        return !guarded ? node : Lambda(n, symbol) is { } block ? n.WithBody(block) : n;
    }

    public override SyntaxNode? VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node)
    {
        var guarded = CanHaveBlock(node);
        var symbol = model.GetSymbolInfo(node).Symbol as IMethodSymbol;
        var n = (ParenthesizedLambdaExpressionSyntax)base.VisitParenthesizedLambdaExpression(node)!;
        return !guarded ? node : Lambda(n, symbol) is { } block ? n.WithBody(block) : n;
    }

    private static AccessorListSyntax Getter(BlockSyntax block) => SyntaxFactory.AccessorList(
        SyntaxFactory.SingletonList(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration, block)));

    private static BlockSyntax? Body(BaseMethodDeclarationSyntax method, IMethodSymbol? symbol) =>
        method.Body is { } body ? Function(body)
        : method.ExpressionBody is { } arrow ? Block(arrow.Expression, symbol)
        : null;

    private static BlockSyntax? Lambda(LambdaExpressionSyntax lambda, IMethodSymbol? symbol) =>
        lambda.Block is { } body ? Function(body) : Block(lambda.ExpressionBody!, symbol);

    private static BlockSyntax Loop(StatementSyntax body) => SyntaxFactory.Block(LoopCheck, body);

    private static BlockSyntax Function(BlockSyntax body) =>
        body.WithStatements(body.Statements.Insert(0, FunctionCheck));

    /// <summary>An expression body as a block, or null when its kind is unknown.</summary>
    private static BlockSyntax? Block(ExpressionSyntax expression, IMethodSymbol? symbol)
    {
        if (symbol is null || symbol.RefKind != RefKind.None)
        {
            return null;
        }

        var end = SyntaxFactory.Token(SyntaxKind.SemicolonToken);
        var hasValue = !symbol.ReturnsVoid
            && !(symbol.IsAsync && symbol.ReturnType is INamedTypeSymbol { IsGenericType: false });
        StatementSyntax statement = expression switch
        {
            ThrowExpressionSyntax thrown => SyntaxFactory.ThrowStatement(thrown.ThrowKeyword, thrown.Expression, end),
            _ when hasValue => SyntaxFactory.ReturnStatement(
                SyntaxFactory.Token(SyntaxKind.ReturnKeyword).WithTrailingTrivia(SyntaxFactory.Space), expression, end),
            _ => SyntaxFactory.ExpressionStatement(expression, end),
        };
        return SyntaxFactory.Block(FunctionCheck, statement);
    }

    // A lambda that becomes an expression tree can't have a block.
    private bool CanHaveBlock(LambdaExpressionSyntax lambda) =>
        model.GetTypeInfo(lambda).ConvertedType is not INamedTypeSymbol { Name: "Expression", IsGenericType: true };
}
