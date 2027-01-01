using KyberWeave.Contracts.Services;
using KyberWeave.Domain.Review.Rules;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Outlines a C# file with the compiler's own parser. Nothing is built, loaded or run.</summary>
public sealed class CSharpSourceOutliner : ISourceOutliner
{
    private static readonly CSharpParseOptions Parsing = new(LanguageVersion.Preview, DocumentationMode.None);

    // Interfaces that carry data or a comparison, not a service that someone injects.
    private static readonly HashSet<string> DataInterfaces = new(StringComparer.Ordinal)
    {
        "IReadOnlyList", "IReadOnlyCollection", "IReadOnlyDictionary", "IReadOnlySet", "IList", "ICollection", "IEnumerable",
        "ISet", "IDictionary", "IComparer", "IEqualityComparer", "IFormatProvider", "IProgress", "IAsyncEnumerable"
    };

    /// <inheritdoc />
    public bool Reads(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public SourceOutline Outline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        SyntaxNode root = CSharpSyntaxTree.ParseText(text, Parsing).GetRoot();

        List<SourceType> types = [];
        List<SourceName> uses = [];
        List<SourceName> imports = [];
        List<SourceName> texts = [];
        List<SourceName> optional = [];
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            switch (node)
            {
                case BaseTypeDeclarationSyntax type:
                    types.Add(TypeOf(KindOf(type), type.Identifier, type.Modifiers));
                    if (type is TypeDeclarationSyntax { ParameterList: { } primary } && type is not RecordDeclarationSyntax)
                        optional.AddRange(OptionalServices(primary, type));
                    break;
                case DelegateDeclarationSyntax type:
                    types.Add(TypeOf("delegate", type.Identifier, type.Modifiers));
                    break;
                case ConstructorDeclarationSyntax constructor:
                    optional.AddRange(OptionalServices(constructor.ParameterList, constructor));
                    break;
                case MemberAccessExpressionSyntax member when IsPlainName(member.Expression) && !IsInsideNameof(member):
                    uses.Add(new SourceName(WithoutSystem(member.ToString()), LineOf(member.Name)));
                    break;
                case ObjectCreationExpressionSyntax created:
                    uses.Add(new SourceName($"new {NameOf(created.Type)}", LineOf(created)));
                    break;
                case UsingDirectiveSyntax { Name: { } imported }:
                    imports.Add(new SourceName(imported.ToString(), LineOf(node)));
                    break;
                case LiteralExpressionSyntax literal when literal.Token.Value is string value:
                    texts.Add(new SourceName(value, LineOf(literal)));
                    break;
                case InterpolatedStringTextSyntax part:
                    texts.Add(new SourceName(part.TextToken.ValueText, LineOf(part)));
                    break;
            }
        }

        return new SourceOutline { Types = types, Uses = uses, Imports = imports, Texts = texts, OptionalServices = optional };
    }

    /// <inheritdoc />
    public IReadOnlyList<SourceMethod> Methods(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<SourceMethod> methods = [];
        foreach (SyntaxNode node in CSharpSyntaxTree.ParseText(text, Parsing).GetRoot().DescendantNodes())
        {
            (string? name, SyntaxNode? body) = node switch
            {
                MethodDeclarationSyntax method => (method.Identifier.Text, (SyntaxNode?)method.Body ?? method.ExpressionBody),
                ConstructorDeclarationSyntax constructor => (constructor.Identifier.Text, (SyntaxNode?)constructor.Body ?? constructor.ExpressionBody),
                LocalFunctionStatementSyntax local => (local.Identifier.Text, (SyntaxNode?)local.Body ?? local.ExpressionBody),
                _ => (null, null)
            };
            if (name is null || body is null)
                continue;

            FileLinePositionSpan place = node.GetLocation().GetLineSpan();
            methods.Add(new SourceMethod(
                name,
                place.StartLinePosition.Line + 1,
                place.EndLinePosition.Line + 1,
                [.. body.DescendantTokens().Select(token => new SourceWord(token.Text, WordKindOf(token)))]));
        }

        return methods;
    }

    private static SourceWordKind WordKindOf(SyntaxToken token) => token.Kind() switch
    {
        SyntaxKind.IdentifierToken => SourceWordKind.Name,
        SyntaxKind.NumericLiteralToken => SourceWordKind.Number,
        SyntaxKind.StringLiteralToken or SyntaxKind.CharacterLiteralToken or SyntaxKind.InterpolatedStringTextToken
            or SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken => SourceWordKind.Text,
        _ => SourceWordKind.Shape
    };

    private static SourceType TypeOf(string kind, SyntaxToken name, SyntaxTokenList modifiers) =>
        new(kind, name.Text, LineOf(name.GetLocation()), [.. modifiers.Select(modifier => modifier.Text)]);

    private static string KindOf(BaseTypeDeclarationSyntax type) => type switch
    {
        InterfaceDeclarationSyntax => "interface",
        RecordDeclarationSyntax => "record",
        StructDeclarationSyntax => "struct",
        EnumDeclarationSyntax => "enum",
        _ => "class"
    };

    /// <summary>
    /// The services of a constructor that the caller may leave out: one with a default value, or one the constructor
    /// replaces with another when it is null. Throwing when it is null is not a replacement.
    /// </summary>
    private static IEnumerable<SourceName> OptionalServices(ParameterListSyntax parameters, SyntaxNode owner)
    {
        Dictionary<string, ParameterSyntax> required = new(StringComparer.Ordinal);
        foreach (ParameterSyntax parameter in parameters.Parameters.Where(one => IsService(one.Type)))
        {
            if (parameter.Default is not null)
                yield return new SourceName($"{NameOf(parameter.Type)} {parameter.Identifier.Text}", LineOf(parameter));
            else
                required[parameter.Identifier.Text] = parameter;
        }

        if (required.Count == 0)
            yield break;

        foreach (BinaryExpressionSyntax fallback in owner.DescendantNodes().OfType<BinaryExpressionSyntax>())
        {
            if (fallback.IsKind(SyntaxKind.CoalesceExpression)
                && fallback.Right is not ThrowExpressionSyntax
                && required.TryGetValue(fallback.Left.ToString(), out ParameterSyntax? parameter))
            {
                yield return new SourceName($"{NameOf(parameter.Type)} {parameter.Identifier.Text}", LineOf(fallback));
            }
        }
    }

    private static bool IsService(TypeSyntax? type)
    {
        string name = NameOf(type);
        return name == "TimeProvider"
            || (name.Length > 2 && name[0] == 'I' && char.IsUpper(name[1]) && !DataInterfaces.Contains(name));
    }

    private static string NameOf(TypeSyntax? type) => type switch
    {
        NullableTypeSyntax nullable => NameOf(nullable.ElementType),
        QualifiedNameSyntax qualified => NameOf(qualified.Right),
        AliasQualifiedNameSyntax alias => NameOf(alias.Name),
        SimpleNameSyntax simple => simple.Identifier.Text,
        null => string.Empty,
        _ => type.ToString()
    };

    private static bool IsPlainName(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax or AliasQualifiedNameSyntax or PredefinedTypeSyntax => true,
        MemberAccessExpressionSyntax member => IsPlainName(member.Expression),
        _ => false
    };

    private static bool IsInsideNameof(SyntaxNode node) =>
        node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } };

    /// <summary><c>System.IO.File.Exists</c> and <c>File.Exists</c> are the same use, so a rule names only the short one.</summary>
    private static string WithoutSystem(string name)
    {
        string plain = name.StartsWith("global::", StringComparison.Ordinal) ? name["global::".Length..] : name;
        if (!plain.StartsWith("System.", StringComparison.Ordinal))
            return plain;

        int member = plain.LastIndexOf('.');
        int type = plain.LastIndexOf('.', member - 1);
        return type < 0 ? plain : plain[(type + 1)..];
    }

    private static int LineOf(SyntaxNode node) => LineOf(node.GetLocation());

    private static int LineOf(Location location) => location.GetLineSpan().StartLinePosition.Line + 1;
}
