using System.Globalization;
using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Skeptic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Plants the mistakes that someone named in words of code.</summary>
public sealed partial class CSharpMistakePlanter
{
    // A worker can be off by a few lines, and the same code further away is other code.
    private const int FarthestLine = 5;

    /// <inheritdoc />
    public PlantedFile PlantAsked(
        string path, string text, IReadOnlyDictionary<int, AskedMistake> asked, IReadOnlySet<int> leaveOut, string switchName)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(leaveOut);

        SyntaxNode root = CSharpSyntaxTree.ParseText(text, Parsing).GetRoot();
        (int Id, SyntaxNode Node, string Broken)[] found =
        [
            .. asked.Where(one => !leaveOut.Contains(one.Key))
                .Select(one => (one.Key, Place: Locate(root, text, one.Value)))
                .Where(one => one.Place is not null)
                .Select(one => (one.Key, one.Place!.Value.Node, one.Place.Value.Broken))
        ];
        ILookup<SyntaxNode, (int Id, string Broken)> planted = found.ToLookup(one => one.Node, one => (one.Id, one.Broken));
        SyntaxNode changed = root.ReplaceNodes(planted.Select(one => one.Key), (original, now) =>
        {
            SyntaxNode replacement = original is StatementSyntax
                ? SyntaxFactory.ParseStatement(planted[original].Aggregate($"{{ {now} }}", (rest, one) => $"if ({On(one.Id)}) {{ {one.Broken} }} else {rest}"))
                : SyntaxFactory.ParseExpression(planted[original].Aggregate($"({now})", (rest, one) => $"({On(one.Id)} ? ({one.Broken}) : {rest})"));
            return replacement.WithTriviaFrom(now);
        });
        return new PlantedFile(
            changed.ToFullString(),
            [.. found.Select(one => new DeliberateMistake(one.Id, path, LineOf(one.Node), $"`{asked[one.Id].Old}` became `{asked[one.Id].New}`", OneLine(one.Node.ToString())))]);

        string On(int id) => string.Create(CultureInfo.InvariantCulture, $"{switchName}.On({id})");
    }

    /// <summary>The smallest piece of code that holds the whole mistake and can stand behind a switch, and how it reads with the mistake.</summary>
    private static (SyntaxNode Node, string Broken)? Locate(SyntaxNode root, string text, AskedMistake asked)
    {
        SourceText source = root.SyntaxTree.GetText();
        string pattern = string.Join(@"\s+", asked.Old.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape));
        (Match Match, int Away) nearest = Regex.Matches(text, pattern, RegexOptions.CultureInvariant)
            .Select(match => (match, Away: Math.Abs(source.Lines.GetLineFromPosition(match.Index).LineNumber + 1 - asked.Line)))
            .Where(one => one.Away <= FarthestLine)
            .OrderBy(one => one.Away)
            .FirstOrDefault();
        if (pattern.Length == 0 || nearest.Match is not { } place)
            return null;

        // "return a;" and "return b" mean the same two statements.
        string broken = asked.New.TrimEnd(';') + (asked.New.Length > 0 && place.Value.EndsWith(';') ? ";" : string.Empty);
        SyntaxNode other = CSharpSyntaxTree.ParseText(text[..place.Index] + broken + text[(place.Index + place.Length)..], Parsing).GetRoot();
        if (other.GetDiagnostics().Any(one => one.Severity == DiagnosticSeverity.Error))
            return null;

        int before = place.Value.AsSpan().CommonPrefixLength(broken);
        int after = Same(place.Value.AsSpan(before), broken.AsSpan(before));
        TextSpan changed = TextSpan.FromBounds(place.Index + before, place.Index + place.Length - after);
        int longer = broken.Length - place.Length;
        ILookup<int, SyntaxNode> others = other.DescendantNodes().ToLookup(one => one.SpanStart);
        foreach (SyntaxNode node in root.DescendantNodes().Where(one => one.Span.Contains(changed) && CanBeExchanged(one)).OrderBy(one => one.Span.Length))
        {
            if (broken.Length == 0 && node is StatementSyntax && node.Span == changed)
                return (node, string.Empty);
            if (others[node.SpanStart].FirstOrDefault(one => one.Span.End == node.Span.End + longer && one is ExpressionSyntax == node is ExpressionSyntax && one is ExpressionSyntax or StatementSyntax) is { } instead)
                return (node, instead.ToString());
        }

        return null;
    }

    private static int Same(ReadOnlySpan<char> one, ReadOnlySpan<char> other)
    {
        int same = 0;
        while (same < one.Length && same < other.Length && one[^(same + 1)] == other[^(same + 1)])
            same++;
        return same;
    }

    private static bool CanBeExchanged(SyntaxNode node) => CanBeSwitched(node) && node switch
    {
        // A name can be a type or a member, and half of a name is no value.
        ExpressionSyntax => node.Parent is not (MemberAccessExpressionSyntax or MemberBindingExpressionSyntax or NameSyntax or PatternSyntax or SwitchLabelSyntax or TypeSyntax or VariableDeclarationSyntax)
            && (node.Parent as InvocationExpressionSyntax)?.Expression != node
            && (node.Parent as AssignmentExpressionSyntax)?.Left != node
            && node.Parent is not ArgumentSyntax { RefKindKeyword.RawKind: not 0 },
        StatementSyntax => node is not (BlockSyntax or LocalDeclarationStatementSyntax or LocalFunctionStatementSyntax) && node.Parent is BlockSyntax,
        _ => false
    };
}
