using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Reads the methods of a C# file with the compiler's own parser.</summary>
internal static partial class CSharpMethods
{
    private static readonly CSharpParseOptions Parsing = new(LanguageVersion.Preview, DocumentationMode.None);

    /// <summary>The methods, constructors and local functions that have a body.</summary>
    /// <param name="text">The text of the file.</param>
    internal static IReadOnlyList<MethodFacts> Read(string text) =>
        [.. CSharpSyntaxTree.ParseText(text, Parsing).GetRoot().DescendantNodes().Select(Of).OfType<MethodFacts>()];

    private static MethodFacts? Of(SyntaxNode node)
    {
        (string? name, SyntaxNode? body, bool canReachItsEnd) = node switch
        {
            MethodDeclarationSyntax method => (method.Identifier.Text, (SyntaxNode?)method.Body ?? method.ExpressionBody, GivesNothing(method.ReturnType)),
            ConstructorDeclarationSyntax constructor => (constructor.Identifier.Text, (SyntaxNode?)constructor.Body ?? constructor.ExpressionBody, true),
            LocalFunctionStatementSyntax local => (local.Identifier.Text, (SyntaxNode?)local.Body ?? local.ExpressionBody, GivesNothing(local.ReturnType)),
            _ => (null, null, false)
        };
        if (name is null || body is null)
            return null;

        // A function inside this one is a method of its own, and what a lambda returns is not what the method returns.
        SyntaxNode[] inside = [.. body.DescendantNodesAndSelf(one => one is not LocalFunctionStatementSyntax)];
        SyntaxNode[] own = [.. inside.Where(one => !one.Ancestors().TakeWhile(outer => outer != body).Any(outer => outer is AnonymousFunctionExpressionSyntax))];
        List<WayOut> ways = [.. own.SelectMany(one => WaysOut(one, body))];
        if (body is BlockSyntax block && (canReachItsEnd || own.Any(one => one is YieldStatementSyntax)) && block.Statements.LastOrDefault() is not (ReturnStatementSyntax or ThrowStatementSyntax))
            ways.Add(new WayOut(block.CloseBraceToken.GetLocation().GetLineSpan().StartLinePosition.Line + 1, "reaches its end", []));

        FileLinePositionSpan place = node.GetLocation().GetLineSpan();
        return new MethodFacts(name, place.StartLinePosition.Line + 1, place.EndLinePosition.Line + 1)
        {
            Promise = CommentAbove(node),
            WaysOut = ways,
            Calls = [.. inside.Select(one => CallOf(one) is { } called ? new SourceName(called, LineOf(one)) : null).OfType<SourceName>()],
            Caught = [.. inside.OfType<CatchClauseSyntax>().Select(one => new SourceName(one.Declaration?.Type.ToString() ?? "everything", LineOf(one)))]
        };
    }

    private static bool GivesNothing(TypeSyntax type) => type.ToString() is "void" or "Task" or "ValueTask";

    private static IEnumerable<WayOut> WaysOut(SyntaxNode node, SyntaxNode body) => node switch
    {
        ReturnStatementSyntax { Expression: { } given } => Endings("return ", given, ConditionsOf(node, body)),
        ReturnStatementSyntax => [new WayOut(LineOf(node), "return", ConditionsOf(node, body))],
        ThrowStatementSyntax => [new WayOut(LineOf(node), MethodReader.OneLine(node.ToString()).TrimEnd(';'), ConditionsOf(node, body))],
        ThrowExpressionSyntax { Parent: not SwitchExpressionArmSyntax } => [new WayOut(LineOf(node), MethodReader.OneLine(node.ToString()), ConditionsOf(node, body))],
        YieldStatementSyntax { Expression: null } => [new WayOut(LineOf(node), "yield break", ConditionsOf(node, body))],
        ArrowExpressionClauseSyntax arrow when arrow == body => Endings("return ", arrow.Expression, []),
        _ => []
    };

    /// <summary>One result for each branch of a conditional or a switch.</summary>
    private static IEnumerable<WayOut> Endings(string word, ExpressionSyntax given, IReadOnlyList<string> when) => given switch
    {
        ParenthesizedExpressionSyntax inner => Endings(word, inner.Expression, when),
        ConditionalExpressionSyntax choice =>
        [
            .. Endings(word, choice.WhenTrue, [.. when, MethodReader.OneLine(choice.Condition.ToString())]),
            .. Endings(word, choice.WhenFalse, [.. when, Not(choice.Condition)])
        ],
        SwitchExpressionSyntax choice => choice.Arms.SelectMany(arm => Endings(word, arm.Expression, [.. when, CaseOf(choice, arm)])),
        ThrowExpressionSyntax => [new WayOut(LineOf(given), MethodReader.OneLine(given.ToString()), when)],
        _ => [new WayOut(LineOf(given), MethodReader.OneLine(word + given), when)]
    };

    private static IReadOnlyList<string> ConditionsOf(SyntaxNode node, SyntaxNode body)
    {
        List<string> conditions = [];
        SyntaxNode inner = node;
        foreach (SyntaxNode outer in node.Ancestors().TakeWhile(one => one != body))
        {
            string? condition = outer switch
            {
                IfStatementSyntax choice => inner == choice.Else ? Not(choice.Condition) : inner == choice.Statement ? MethodReader.OneLine(choice.Condition.ToString()) : null,
                ConditionalExpressionSyntax choice => inner == choice.WhenFalse ? Not(choice.Condition) : inner == choice.WhenTrue ? MethodReader.OneLine(choice.Condition.ToString()) : null,
                BinaryExpressionSyntax either when either.IsKind(SyntaxKind.CoalesceExpression) && inner == either.Right => $"{MethodReader.OneLine(either.Left.ToString())} is null",
                SwitchSectionSyntax { Parent: SwitchStatementSyntax choice } section =>
                    MethodReader.OneLine($"{choice.Expression}: {string.Join(' ', section.Labels.Select(label => label.ToString().TrimEnd(':')))}"),
                SwitchExpressionArmSyntax { Parent: SwitchExpressionSyntax choice } arm => CaseOf(choice, arm),
                CatchClauseSyntax caught => MethodReader.OneLine($"catch {caught.Declaration} {caught.Filter}"),
                CommonForEachStatementSyntax loop => MethodReader.OneLine($"for each of {loop.Expression}"),
                WhileStatementSyntax loop => MethodReader.OneLine($"while {loop.Condition}"),
                ForStatementSyntax loop => MethodReader.OneLine($"for {loop.Condition}"),
                _ => null
            };
            if (condition is not null)
                conditions.Insert(0, condition);
            inner = outer;
        }

        return conditions;
    }

    private static string Not(ExpressionSyntax condition) => $"not ({MethodReader.OneLine(condition.ToString())})";

    private static string CaseOf(SwitchExpressionSyntax choice, SwitchExpressionArmSyntax arm) =>
        MethodReader.OneLine($"{choice.GoverningExpression} is {arm.Pattern} {arm.WhenClause}");

    private static string? CallOf(SyntaxNode node) => node switch
    {
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } => member.Name.Identifier.Text,
        InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax member } => member.Name.Identifier.Text,
        InvocationExpressionSyntax { Expression: SimpleNameSyntax { Identifier.Text: not "nameof" } plain } => plain.Identifier.Text,
        ObjectCreationExpressionSyntax created => $"new {(created.Type is GenericNameSyntax generic ? generic.Identifier.Text : created.Type.ToString())}",
        ElementAccessExpressionSyntax { ArgumentList.Arguments: [{ Expression: LiteralExpressionSyntax { Token.Value: int } at }] } => $"[{at}]",
        ElementAccessExpressionSyntax { ArgumentList.Arguments: [{ Expression: PrefixUnaryExpressionSyntax { OperatorToken.Text: "^" } at }] } => $"[{at}]",
        _ => null
    };

    private static string? CommentAbove(SyntaxNode node)
    {
        string[] lines =
        [
            .. node.GetLeadingTrivia().Where(one => one.IsKind(SyntaxKind.SingleLineCommentTrivia))
                .Select(one => one.ToString()).Where(one => one.StartsWith("///", StringComparison.Ordinal)).Select(one => one[3..].Trim())
        ];
        if (lines.Length == 0)
            return null;

        string said = string.Join(' ', lines);
        return said.Contains("<inheritdoc", StringComparison.Ordinal)
            ? "what the member it implements or overrides says"
            : string.Join(' ', Markup().Replace(Named().Replace(said, " ${name} "), " ").Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static int LineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    [GeneratedRegex("""<(?:see|paramref|typeparamref|param|exception|typeparam)\s+\w+="(?:\w:)?(?<name>[^"]*)"\s*/?>""", RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    [GeneratedRegex("</?[a-zA-Z][^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex Markup();
}
