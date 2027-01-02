using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Evidence;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Finds changed code that is often wrong: a dropped error, a value that never changes, and a second read right after the first.</summary>
/// <remarks>Each can be right, so each becomes a question and never a finding.</remarks>
internal static partial class Suspicions
{
    /// <summary>The question about a dropped error.</summary>
    internal const char Dropped = 'i';

    /// <summary>The question about a value that is always the same.</summary>
    internal const char Fixed = 'j';

    /// <summary>The question about a second read.</summary>
    internal const char Twice = 'k';

    private const int CloseBy = 5;

    private static readonly CSharpParseOptions Parsing = new(LanguageVersion.Preview, DocumentationMode.None);

    /// <summary>What looks wrong on the changed lines.</summary>
    /// <param name="source">The file.</param>
    internal static IReadOnlyList<Suspicion> In(ChangedSource source) => source.Language switch
    {
        null => [],
        SourceLanguage.CSharp => [.. InCSharp(source).OrderBy(one => one.Line)],
        _ => [.. InPlainText(source).OrderBy(one => one.Line)]
    };

    private static IEnumerable<Suspicion> InCSharp(ChangedSource source)
    {
        SyntaxNode root = CSharpSyntaxTree.ParseText(source.Text, Parsing).GetRoot();
        foreach (CatchClauseSyntax caught in root.DescendantNodes().OfType<CatchClauseSyntax>())
        {
            // A comment there says why, and a reader can judge that without being asked.
            if (caught.Block.Statements.Count == 0 && !caught.DescendantTrivia().Any(IsComment) && source.IsTouched(LineOf(caught), LastLineOf(caught)))
                yield return DroppedAt(LineOf(caught));
        }

        foreach (IGrouping<string, (ExpressionSyntax Value, bool IsReported)> property in root.DescendantNodes().SelectMany(GivenIn).GroupBy(one => one.Name, one => (one.Value, one.IsReported), StringComparer.Ordinal))
        {
            if (!property.All(one => IsNothing(one.Value)))
                continue;

            foreach (ExpressionSyntax value in property.Where(one => one.IsReported && source.Added.Contains(LineOf(one.Value))).Select(one => one.Value))
                yield return new Suspicion(LineOf(value), Fixed, string.Create(CultureInfo.InvariantCulture, $"line {LineOf(value)} always gives `{property.Key}` the value `{value}`"));
        }

        foreach (Suspicion one in ReadTwice(source, root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(call => call.ArgumentList.Arguments.Count == 0 && call.Expression is MemberAccessExpressionSyntax)
            .Select(call => (call.ToString(), LineOf(call)))))
        {
            yield return one;
        }
    }

    /// <summary>The values that properties get. Only those an object is made with are reported: a later one, or a copy made with <c>with</c>, clears a value on purpose.</summary>
    private static IEnumerable<(string Name, ExpressionSyntax Value, bool IsReported)> GivenIn(SyntaxNode node) => node switch
    {
        AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax made } given => [(given.Left.ToString(), given.Right, made.IsKind(SyntaxKind.ObjectInitializerExpression))],
        AnonymousObjectMemberDeclaratorSyntax { NameEquals: { } name } given => [(name.Name.Identifier.Text, given.Expression, true)],
        AssignmentExpressionSyntax given when PropertyIn(given.Left) is { } name => [(name, given.IsKind(SyntaxKind.SimpleAssignmentExpression) ? given.Right : given, false)],
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression } counted when PropertyIn(counted.Operand) is { } name => [(name, counted, false)],
        PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } counted when PropertyIn(counted.Operand) is { } name => [(name, counted, false)],
        _ => []
    };

    private static string? PropertyIn(ExpressionSyntax target) => target switch
    {
        MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
        IdentifierNameSyntax own => own.Identifier.Text,
        _ => null
    };

    private static IEnumerable<Suspicion> InPlainText(ChangedSource source)
    {
        string code = string.Join('\n', source.Code);
        foreach (Match caught in EmptyCatch().Matches(source.Text).Where(one => one.Index + "catch".Length < code.Length && code[one.Index] == source.Text[one.Index]))
        {
            int line = LineAt(source.Text, caught.Index);
            if (source.IsTouched(line, LineAt(source.Text, caught.Index + caught.Length)))
                yield return DroppedAt(line);
        }

        foreach (Suspicion one in ReadTwice(source, source.Code.Index().SelectMany(line => Call().Matches(line.Item).Select(call => (call.Value, line.Index + 1)))))
            yield return one;
    }

    private static IEnumerable<Suspicion> ReadTwice(ChangedSource source, IEnumerable<(string Call, int Line)> calls)
    {
        Dictionary<string, int> last = new(StringComparer.Ordinal);
        foreach ((string call, int line) in calls.OrderBy(one => one.Line))
        {
            Match read = Call().Match(call);
            if (!read.Success || read.Length != call.Length || Moves().IsMatch(call))
                continue;

            if (last.TryGetValue(call, out int first) && line > first && line - first <= CloseBy
                && (source.Added.Contains(first) || source.Added.Contains(line)) && source.MethodAt(first) is { } method && method == source.MethodAt(line))
            {
                yield return new Suspicion(line, Twice, string.Create(CultureInfo.InvariantCulture, $"the lines {first} and {line} both call `{call}`"));
            }

            last[call] = line;
        }
    }

    private static Suspicion DroppedAt(int line) =>
        new(line, Dropped, string.Create(CultureInfo.InvariantCulture, $"line {line} catches an error and does nothing with it"));

    private static bool IsComment(SyntaxTrivia one) => one.IsKind(SyntaxKind.SingleLineCommentTrivia) || one.IsKind(SyntaxKind.MultiLineCommentTrivia);

    private static bool IsNothing(ExpressionSyntax value) => value switch
    {
        CastExpressionSyntax cast => IsNothing(cast.Expression),
        LiteralExpressionSyntax literal => literal.IsKind(SyntaxKind.NullLiteralExpression) || literal.Token.Value is 0,
        _ => false
    };

    private static int LineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private static int LastLineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().EndLinePosition.Line + 1;

    private static int LineAt(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    [GeneratedRegex(@"\bcatch\b\s*(?:\([^(){}]*\)\s*)?\{\s*\}|(?<=\.)catch\(\s*(?:\([^()]*\)|\w+)\s*=>\s*(?:\{\s*\}|undefined|null)\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex EmptyCatch();

    [GeneratedRegex(@"(?<![\w.])\w+(?:\.\w+)*\.(?:[Rr]ead|[Ll]oad|[Gg]et|[Ff]etch)\w*\(\)", RegexOptions.CultureInvariant)]
    private static partial Regex Call();

    // A reader or a stream gives the next piece each time. The others only turn a value that is already there into another type.
    [GeneratedRegex(@"(?:[Rr]eader|[Ss]tream|[Rr]andom)\w*\.\w+\(\)$|\.(?:Read(?:Line|Byte|Key|Char)?|GetType|GetHashCode|GetEnumerator|GetString|GetRawText|GetArrayLength|GetBoolean|GetDateTime\w*|GetDouble|GetDecimal|GetGuid|GetInt\d+)\(\)$", RegexOptions.CultureInvariant)]
    private static partial Regex Moves();
}
