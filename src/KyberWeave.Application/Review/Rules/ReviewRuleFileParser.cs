using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Reads a rule file, and refuses the whole file for the first thing in it that is not a usable rule.</summary>
/// <remarks>
/// A rule that is misspelled and skipped looks the same as a rule that holds, so nothing is skipped: an unknown field,
/// a missing reason or a pattern that cannot be used refuses the file and names the rule.
/// </remarks>
public static class ReviewRuleFileParser
{
    /// <summary>The severities a rule can have, the most serious first.</summary>
    public static readonly IReadOnlyList<string> Severities = ["critical", "major", "minor", "nitpick"];

    /// <summary>How serious a rule is: 0 for the most serious.</summary>
    /// <param name="rule">The rule.</param>
    internal static int Rank(ReviewRule rule) => Severities.TakeWhile(severity => severity != rule.Severity).Count();

    /// <summary>The kinds of type a rule can allow, in any language that has a parser.</summary>
    public static readonly IReadOnlyList<string> TypeKinds =
        ["interface", "class", "record", "struct", "enum", "delegate", "protocol", "actor", "extension", "trait", "type"];

    /// <summary>How a rule is written in JSON, in both rule files.</summary>
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        RespectNullableAnnotations = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        WriteIndented = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { LeaveOutEmptyLists } },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Reads the rules of one file.</summary>
    /// <param name="json">The text of the file.</param>
    public static ReviewRuleFile Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        RuleDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<RuleDocument>(json, Options);
        }
        catch (JsonException ex)
        {
            return new ReviewRuleFile([], ex.Message);
        }

        if (document is null)
            return new ReviewRuleFile([], "The file is empty.");

        return Problem(document.Rules) is { } problem
            ? new ReviewRuleFile([], problem)
            : new ReviewRuleFile(document.Rules, null);
    }

    /// <summary>What is wrong with a set of rules, or null when every one can be used.</summary>
    /// <param name="rules">The rules.</param>
    public static string? Problem(IReadOnlyList<ReviewRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReviewRule rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Id))
                return "A rule has no id.";
            if (!seen.Add(rule.Id))
                return $"Two rules are called '{rule.Id}'.";
            if (Problem(rule) is { } problem)
                return $"Rule '{rule.Id}': {problem}";
        }

        return null;
    }

    private static string? Problem(ReviewRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Why))
            return "it does not say why it exists (\"why\").";
        if (rule.In.Count == 0 || rule.In.Concat(rule.NotIn).Any(string.IsNullOrWhiteSpace))
            return "it does not say which files it covers (\"in\"), or a path in it is empty.";
        if (!Severities.Contains(rule.Severity, StringComparer.Ordinal))
            return $"its severity is '{rule.Severity}'. Use one of: {string.Join(", ", Severities)}.";
        if (rule.Except.Any(one => string.IsNullOrWhiteSpace(one.Name) || string.IsNullOrWhiteSpace(one.Why)))
            return "an exception has no name or no reason.";
        if (!ChecksSomething(rule))
            return "it forbids nothing, so it would always pass.";
        if (rule.TypesAllowed?.FirstOrDefault(kind => !TypeKinds.Contains(kind, StringComparer.Ordinal)) is { } unknown)
            return $"it allows the type '{unknown}'. Use one of: {string.Join(", ", TypeKinds)}.";

        return new[] { rule.FileNamesForbidden, rule.TypeNamesForbidden, rule.TextForbidden }
            .Select(PatternProblem)
            .FirstOrDefault(problem => problem is not null);
    }

    /// <summary>Whether a rule forbids anything at all.</summary>
    /// <param name="rule">The rule.</param>
    internal static bool ChecksSomething(ReviewRule rule) =>
        rule.OptionalServicesForbidden
        || rule.TypesAllowed is not null
        || rule.ReferencesAllowed is not null
        || new[] { rule.FileNamesForbidden, rule.TypeNamesForbidden, rule.TextForbidden }.Any(pattern => !string.IsNullOrEmpty(pattern))
        || new[] { rule.ModifiersForbidden, rule.UsesForbidden, rule.ImportsForbidden, rule.ReferencesForbidden }.Any(list => list is { Count: > 0 });

    private static string? PatternProblem(string? pattern)
    {
        if (pattern is null)
            return null;

        try
        {
            _ = Pattern(pattern);
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return $"the pattern '{pattern}' cannot be used: {ex.Message}";
        }
    }

    /// <summary>A rule's pattern, in the mode that takes time in proportion to the text whatever the pattern is.</summary>
    /// <param name="pattern">The pattern as written.</param>
    internal static Regex Pattern(string pattern) => new(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    private static void LeaveOutEmptyLists(JsonTypeInfo type)
    {
        if (type.Type != typeof(ReviewRule))
            return;

        foreach (JsonPropertyInfo property in type.Properties.Where(one => typeof(IEnumerable).IsAssignableFrom(one.PropertyType) && one.PropertyType != typeof(string)))
            property.ShouldSerialize = static (_, value) => value is IEnumerable list && list.GetEnumerator().MoveNext();
    }

    private sealed record RuleDocument
    {
        public required IReadOnlyList<ReviewRule> Rules { get; init; }
    }
}
