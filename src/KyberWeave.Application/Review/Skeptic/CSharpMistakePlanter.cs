using System.Globalization;
using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Skeptic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Plants mistakes in C#: a condition reversed or loosened, a <c>!</c> dropped, a call left out.</summary>
/// <remarks>Every mistake goes into one build and is switched on alone by an environment variable, so the copy is compiled once.</remarks>
public sealed partial class CSharpMistakePlanter : IMistakePlanter
{
    private const int CodeShown = 120;

    private static readonly CSharpParseOptions Parsing = new(LanguageVersion.Preview, DocumentationMode.None);

    private static readonly Dictionary<string, string> Opposites = new(StringComparer.Ordinal)
    {
        ["=="] = "!=",
        ["!="] = "==",
        ["<"] = "<=",
        ["<="] = "<",
        [">"] = ">=",
        [">="] = ">",
        ["&&"] = "||",
        ["||"] = "&&"
    };

    /// <inheritdoc />
    public bool Reads(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public PlantedFile Plant(string path, string text, IReadOnlySet<int> lines, int firstId, IReadOnlySet<int> leaveOut, string switchName)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(leaveOut);

        SyntaxNode root = CSharpSyntaxTree.ParseText(text, Parsing).GetRoot();
        Dictionary<SyntaxNode, (int Id, string Broken)> planted = [];
        List<DeliberateMistake> mistakes = [];
        int id = firstId - 1;
        foreach (SyntaxNode node in root.DescendantNodes().Where(one => lines.Contains(LineOf(one)) && CanBeSwitched(one)))
        {
            if (Break(node) is not { } broken)
                continue;

            id++;
            if (leaveOut.Contains(id))
                continue;
            planted[node] = (id, broken.Code);
            mistakes.Add(new DeliberateMistake(id, path, LineOf(node), broken.What, OneLine(node.ToString())));
        }

        // The rewriter works from the inside out, so a mistake inside another stays a mistake of its own.
        SyntaxNode changed = root.ReplaceNodes(planted.Keys, (original, now) =>
        {
            (int number, string broken) = planted[original];
            string on = string.Create(CultureInfo.InvariantCulture, $"{switchName}.On({number})");
            SyntaxNode replacement = original is StatementSyntax
                ? SyntaxFactory.ParseStatement($"if (!{on}) {{ {now} }}")
                : SyntaxFactory.ParseExpression($"({on} ? ({broken}) : ({now}))");
            return replacement.WithTriviaFrom(now);
        });
        return new PlantedFile(changed.ToFullString(), mistakes);
    }

    /// <inheritdoc />
    public string Switch(string switchName, string variable) =>
        $$"""
        internal static class {{switchName}}
        {
            private static readonly int[] Active = System.Array.ConvertAll((System.Environment.GetEnvironmentVariable("{{variable}}") ?? "0").Split(','), int.Parse);

            internal static bool On(int mistake) => System.Array.IndexOf(Active, mistake) >= 0;
        }
        """;

    private static (string Code, string What)? Break(SyntaxNode node) => node switch
    {
        BinaryExpressionSyntax binary when Opposites.TryGetValue(binary.OperatorToken.Text, out string? other) =>
            ($"({binary.Left}) {other} ({binary.Right})", $"`{binary.OperatorToken.Text}` became `{other}`"),
        PrefixUnaryExpressionSyntax not when not.IsKind(SyntaxKind.LogicalNotExpression) => (not.Operand.ToString(), "the `!` was dropped"),
        InvocationExpressionSyntax { Parent: IfStatementSyntax } condition => ($"!({condition})", "the condition was reversed"),
        ExpressionStatementSyntax { Expression: InvocationExpressionSyntax or AwaitExpressionSyntax, Parent: BlockSyntax } call
            when !call.ToString().Contains("ThrowIf", StringComparison.Ordinal) => (string.Empty, "the call was left out"),
        _ => null
    };

    /// <summary>Whether a node may stand behind a switch: constants may not, and neither may code that declares a variable used later.</summary>
    private static bool CanBeSwitched(SyntaxNode node) =>
        !node.DescendantNodesAndSelf().Any(inner => inner is SingleVariableDesignationSyntax or DeclarationExpressionSyntax)
        && !node.Ancestors().Any(outer => outer is AttributeSyntax or ParameterSyntax or QueryExpressionSyntax or EnumMemberDeclarationSyntax
            || (outer is FieldDeclarationSyntax field && field.Modifiers.Any(SyntaxKind.ConstKeyword))
            || outer is LocalDeclarationStatementSyntax { IsConst: true });

    private static int LineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private static string OneLine(string code)
    {
        string line = string.Join(' ', code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= CodeShown ? line : line[..CodeShown] + "…";
    }
}
