using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Evidence;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace KyberWeave.Application.Review.Evidence;

/// <summary>Counts the lines, parameters and branches of methods.</summary>
internal static partial class MethodSizes
{
    private static readonly CSharpParseOptions Parsing = new(LanguageVersion.Preview, DocumentationMode.None);

    /// <summary>The sizes of all methods of a changed file, as they are now.</summary>
    /// <param name="source">The file.</param>
    internal static IReadOnlyList<MethodSize> Now(ChangedSource source) => source.Language == SourceLanguage.CSharp
        ? InCSharp(source.Text)
        : [.. source.Methods.Select(method => Plain(method, source.Code))];

    /// <summary>The sizes of all methods in a C# text.</summary>
    /// <param name="text">The text.</param>
    internal static IReadOnlyList<MethodSize> InCSharp(string text) =>
        [.. CSharpSyntaxTree.ParseText(text, Parsing).GetRoot().DescendantNodes().Select(Of).OfType<MethodSize>()];

    /// <summary>The sizes of the methods with a name in the code of another language.</summary>
    /// <param name="code">The lines, without comments and texts.</param>
    /// <param name="name">The name.</param>
    /// <remarks>An index knows only the code as it is now, so the end of an older method comes from its layout.</remarks>
    internal static IEnumerable<MethodSize> Declared(string[] code, string name)
    {
        string text = string.Join('\n', code);
        foreach (Match found in Declaration(name).Matches(text))
        {
            int first = text.AsSpan(0, found.Index).Count('\n');
            int depth = DepthOf(code[first]);
            int last = Array.FindIndex(code, first + 1, line => line.Length > 0 && DepthOf(line) == depth && line.Trim() is ['}' or ')', ..] and not [.., '{']);
            string[] own = code[first..(last < 0 ? code.Length : last + 1)];
            yield return new MethodSize(name, first + 1, first + own.Length, LinesIn(own), ParametersIn(string.Join('\n', own), name));
        }
    }

    private static MethodSize? Of(SyntaxNode node)
    {
        // A record is data: its parameters are its fields.
        (string? name, ParameterListSyntax? parameters, SyntaxNode? body) = node switch
        {
            MethodDeclarationSyntax method => ($"{OwnerOf(method)}.{method.Identifier.Text}", method.ParameterList, (SyntaxNode?)method.Body ?? method.ExpressionBody),
            ConstructorDeclarationSyntax { Parent: not RecordDeclarationSyntax } constructor =>
                ($"new {constructor.Identifier.Text}", constructor.ParameterList, (SyntaxNode?)constructor.Body ?? constructor.ExpressionBody),
            LocalFunctionStatementSyntax local => ($"{OwnerOf(local)}.{local.Identifier.Text}", local.ParameterList, (SyntaxNode?)local.Body ?? local.ExpressionBody),
            TypeDeclarationSyntax { ParameterList: { } primary } type and not RecordDeclarationSyntax => ($"new {type.Identifier.Text}", primary, primary),
            _ => (null, null, null)
        };
        if (name is null || parameters is null || body is null)
            return null;

        SyntaxNode counted = body == parameters ? parameters : node;
        FileLinePositionSpan place = counted.GetLocation().GetLineSpan();
        return new MethodSize(
            name,
            place.StartLinePosition.Line + 1,
            place.EndLinePosition.Line + 1,
            counted.DescendantTokens().Select(token => token.GetLocation().GetLineSpan().StartLinePosition.Line).Distinct().Count(),
            parameters.Parameters.Count)
        {
            Branches = body.DescendantNodes(one => one is not LocalFunctionStatementSyntax).Count(IsBranch)
        };
    }

    private static string OwnerOf(SyntaxNode node) => node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text ?? string.Empty;

    // A switch is one branch: its cases stand side by side, and a reader takes them in at once.
    private static bool IsBranch(SyntaxNode node) => node is IfStatementSyntax or ConditionalExpressionSyntax or SwitchStatementSyntax or SwitchExpressionSyntax
        or CommonForEachStatementSyntax or ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax or CatchClauseSyntax;

    private static MethodSize Plain(MethodFacts method, string[] code) => new(
        method.Name,
        method.Line,
        method.EndLine,
        LinesIn(code[(method.Line - 1)..Math.Min(method.EndLine, code.Length)]),
        ParametersIn(string.Join('\n', code[(method.Line - 1)..Math.Min(method.EndLine, code.Length)]), method.Name));

    private static int LinesIn(string[] code) => code.Count(line => !string.IsNullOrWhiteSpace(line));

    private static int DepthOf(string line) => line.Length - line.TrimStart().Length;

    private static int ParametersIn(string code, string name)
    {
        Match declared = Declaration(name).Match(code);
        if (!declared.Success)
            return 0;

        int count = 0;
        bool inDefault = false;
        int start = declared.Index + declared.Length;
        for (int at = start; at < code.Length; at++)
        {
            if (code[at] is ',' or ')')
            {
                // Rust names the object itself first, and that is no parameter.
                string one = code[start..at].Trim();
                count += one.Length == 0 || Itself().IsMatch(one) ? 0 : 1;
                start = at + 1;
                inDefault = false;
                if (code[at] == ')')
                    return count;
            }

            // A sign right after the = has nothing before it to compare: it opens the type parameters of a function.
            if (code[at] is '(' or '[' or '{' or '<')
                at = EndOf(code, at, inDefault && !code[start..at].TrimEnd().EndsWith('='));
            inDefault |= Assigns(code, at);
        }

        return count;
    }

    /// <summary>Where the bracket closes, or where it starts when nothing closes it.</summary>
    /// <remarks>
    ///     In a default value the sign may compare. What looks like its end is then in the default value of a later
    ///     parameter, so the = of that parameter comes first.
    /// </remarks>
    private static int EndOf(string code, int start, bool inDefault)
    {
        Stack<char> open = new([code[start]]);
        for (int at = start + 1; at < code.Length; at++)
        {
            if (inDefault && Assigns(code, at) && open.All(one => one == '<'))
                return start;

            bool closesTypes = code[at] == '>' && code[at - 1] is not ('=' or '-') && open.Peek() == '<';
            if (code[at] is '(' or '[' or '{' or '<')
            {
                open.Push(code[at]);
            }
            else if (closesTypes || code[at] is ')' or ']' or '}')
            {
                // A sign that is still open when its surroundings close was no bracket: it compared two values.
                while (!closesTypes && open.TryPeek(out char last) && last == '<')
                    _ = open.Pop();
                if (!open.TryPop(out _))
                    return start;
                if (open.Count == 0)
                    return at;
            }
        }

        return start;
    }

    /// <summary>Whether the character is an = that gives a value, and not a part of a comparison or an arrow.</summary>
    private static bool Assigns(string code, int at) => code[at] == '=' && code[at - 1] is not ('=' or '!' or '<')
        && at + 1 < code.Length && code[at + 1] is not ('=' or '>');

    private static Regex Declaration(string name) => new(
        $$"""(?:\b(?:fn|func|function)\s*\*?\s*{{Regex.Escape(name)}}|\b(?:const|let|var)\s+{{Regex.Escape(name)}}\b[^=\n]*=\s*(?:async\b\s*)?(?:function\b\s*\*?\s*\w*)?|^[ \t]*(?:(?:public|private|protected|static|async|override|get|set)\s+)*{{Regex.Escape(name)}})\s*(?:<[^()]*>)?\s*\(""",
        RegexOptions.CultureInvariant | RegexOptions.Multiline,
        TimeSpan.FromSeconds(5));

    [GeneratedRegex(@"^&?(?:'\w+\s+)?(?:mut\s+)?self\b", RegexOptions.CultureInvariant)]
    private static partial Regex Itself();
}
