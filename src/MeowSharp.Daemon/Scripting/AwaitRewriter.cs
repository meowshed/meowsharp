// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MeowSharp.Daemon.Scripting;

/// <summary>Makes `await (task)` inside a block of a script wait for the task.</summary>
/// <remarks>
/// The parser takes it for a call of a method named `await` there, because a script has no method that is marked as
/// asynchronous. The text stays the same, so that places in errors are right.
/// </remarks>
internal sealed class AwaitRewriter : CSharpSyntaxRewriter
{
    /// <summary>The tree with these calls turned into waiting, or the same tree when it has none.</summary>
    public static SyntaxTree Rewrite(SyntaxTree tree, CancellationToken cancellationToken)
    {
        var root = tree.GetRoot(cancellationToken);
        var changed = new AwaitRewriter().Visit(root)!;
        return ReferenceEquals(changed, root) ? tree : tree.WithRootAndOptions(changed, tree.Options);
    }

    /// <inheritdoc/>
    public override SyntaxNode? Visit(SyntaxNode? node)
    {
        // `await (task).Result.Name` waits for all of `(task).Result.Name`, so the outermost expression is the one to turn.
        if (node is not ExpressionSyntax expression || FindCall(expression) is not { } call)
        {
            return base.Visit(node);
        }

        var list = call.ArgumentList;
        var task = SyntaxFactory.ParenthesizedExpression(list.OpenParenToken, list.Arguments[0].Expression, list.CloseParenToken);
        var operand = expression.ReplaceNode(call, task);
        var keyword = ((IdentifierNameSyntax)call.Expression).Identifier;
        return SyntaxFactory.AwaitExpression(
            SyntaxFactory.Token(keyword.LeadingTrivia, SyntaxKind.AwaitKeyword, keyword.TrailingTrivia),
            (ExpressionSyntax)base.Visit(operand)!);
    }

    // The call that an expression such as `await (task).A.B()` begins with.
    private static InvocationExpressionSyntax? FindCall(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case InvocationExpressionSyntax
                {
                    Expression: IdentifierNameSyntax { Identifier.Text: "await" },
                    ArgumentList.Arguments: [{ NameColon: null, RefKindKeyword.RawKind: 0 }],
                } call:
                    return call;
                case InvocationExpressionSyntax call:
                    expression = call.Expression;
                    break;
                case MemberAccessExpressionSyntax access:
                    expression = access.Expression;
                    break;
                case ElementAccessExpressionSyntax access:
                    expression = access.Expression;
                    break;
                case ConditionalAccessExpressionSyntax access:
                    expression = access.Expression;
                    break;
                case PostfixUnaryExpressionSyntax postfix:
                    expression = postfix.Operand;
                    break;
                default:
                    return null;
            }
        }
    }
}
