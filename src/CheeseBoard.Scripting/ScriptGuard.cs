using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CheeseBoard.Scripting;

/// <summary>
/// Keeps a running script stoppable: the host puts a <see cref="Check"/> into every loop and function, so that an endless
/// loop ends with Stop or its time limit, and an endless recursion does not take the app down. It is no sandbox: a script
/// can do what its user can.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ScriptGuard
{
    [ThreadStatic]
    private static CancellationToken _cancel;

    [ThreadStatic]
    private static long _until;

    [ThreadStatic]
    private static uint _calls;

    /// <summary>Called from inside scripts.</summary>
    public static void Check()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        // The clock costs more than the call.
        if ((++_calls & 63) != 0) return;
        _cancel.ThrowIfCancellationRequested();
        if (_until != 0 && Stopwatch.GetTimestamp() > _until) throw new TimeoutException("it takes too long (an endless loop?)");
    }

    /// <summary>Runs a piece of a script on this thread under a limit.</summary>
    internal static void Run(Action action, TimeSpan limit, CancellationToken cancel)
    {
        var outer = (_cancel, _until);
        (_cancel, _until) = (cancel, limit == Timeout.InfiniteTimeSpan ? 0 : Stopwatch.GetTimestamp() + (long)(limit.TotalSeconds * Stopwatch.Frequency));
        try
        {
            action();
        }
        finally
        {
            (_cancel, _until) = outer;
        }
    }

    /// <summary>The code with the checks in it, every statement on its old line.</summary>
    internal static string Instrument(SyntaxTree tree) => new Rewriter().Visit(tree.GetRoot()).ToFullString();

    private sealed class Rewriter : CSharpSyntaxRewriter
    {
        private static readonly StatementSyntax Call = SyntaxFactory.ParseStatement("global::CheeseBoard.Scripting.ScriptGuard.Check();");

        private static BlockSyntax Checked(StatementSyntax body) => body is BlockSyntax block
            ? block.WithStatements(block.Statements.Insert(0, Call))
            : SyntaxFactory.Block(Call, body);

        public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node) =>
            base.VisitWhileStatement(node) is WhileStatementSyntax n ? n.WithStatement(Checked(n.Statement)) : null;

        public override SyntaxNode? VisitDoStatement(DoStatementSyntax node) =>
            base.VisitDoStatement(node) is DoStatementSyntax n ? n.WithStatement(Checked(n.Statement)) : null;

        public override SyntaxNode? VisitForStatement(ForStatementSyntax node) =>
            base.VisitForStatement(node) is ForStatementSyntax n ? n.WithStatement(Checked(n.Statement)) : null;

        public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node) =>
            base.VisitForEachStatement(node) is ForEachStatementSyntax n ? n.WithStatement(Checked(n.Statement)) : null;

        public override SyntaxNode? VisitForEachVariableStatement(ForEachVariableStatementSyntax node) =>
            base.VisitForEachVariableStatement(node) is ForEachVariableStatementSyntax n ? n.WithStatement(Checked(n.Statement)) : null;

        public override SyntaxNode? VisitLabeledStatement(LabeledStatementSyntax node) =>
            base.VisitLabeledStatement(node) is LabeledStatementSyntax n ? n.WithStatement(Checked(n.Statement)) : null;

        public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            if (base.VisitMethodDeclaration(node) is not MethodDeclarationSyntax n) return null;
            if (n.Body is { } body) return n.WithBody(Checked(body));
            return Block(n.ExpressionBody, n.ReturnType, n.Modifiers) is { } block ? n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block) : n;
        }

        public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
        {
            if (base.VisitLocalFunctionStatement(node) is not LocalFunctionStatementSyntax n) return null;
            if (n.Body is { } body) return n.WithBody(Checked(body));
            return Block(n.ExpressionBody, n.ReturnType, n.Modifiers) is { } block ? n.WithExpressionBody(null).WithSemicolonToken(default).WithBody(block) : n;
        }

        // "int F(int n) => F(n + 1);" recurses as well as one with a body.
        private static BlockSyntax? Block(ArrowExpressionClauseSyntax? arrow, TypeSyntax returns, SyntaxTokenList modifiers)
        {
            if (arrow is null || returns is RefTypeSyntax || modifiers.Any(SyntaxKind.AsyncKeyword) || arrow.Expression is ThrowExpressionSyntax) return null;
            var nothing = returns is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword };
            StatementSyntax statement = nothing
                ? SyntaxFactory.ExpressionStatement(arrow.Expression)
                : SyntaxFactory.ReturnStatement(SyntaxFactory.Token(SyntaxKind.ReturnKeyword).WithTrailingTrivia(SyntaxFactory.Space), arrow.Expression, SyntaxFactory.Token(SyntaxKind.SemicolonToken));
            return SyntaxFactory.Block(Call, statement).WithTrailingTrivia(SyntaxFactory.ElasticMarker, SyntaxFactory.EndOfLine("\n"));
        }
    }
}
