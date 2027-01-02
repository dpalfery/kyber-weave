using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Reads and writes the rules made from the project's guidance, and checks a model's answer before it becomes one.</summary>
internal static partial class GeneratedRuleFile
{
    /// <summary>The fingerprint of a guidance text. The same text has the same fingerprint on every platform.</summary>
    /// <param name="guidance">The text of a guidance file.</param>
    internal static string Fingerprint(string guidance) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(guidance.ReplaceLineEndings("\n").Trim())));

    /// <summary>The text of the file.</summary>
    /// <param name="rules">What was made from the guidance.</param>
    internal static string Write(GeneratedReviewRules rules) =>
        JsonSerializer.Serialize(rules, ReviewRuleFileParser.Options).ReplaceLineEndings("\n") + "\n";

    /// <summary>Reads the file.</summary>
    /// <param name="json">Its text.</param>
    /// <returns>What it holds, or what is wrong with it.</returns>
    internal static (GeneratedReviewRules? Rules, string? Problem) Parse(string json)
    {
        try
        {
            GeneratedReviewRules? read = JsonSerializer.Deserialize<GeneratedReviewRules>(json, ReviewRuleFileParser.Options);
            return read is null ? (null, "The file is empty.")
                : ReviewRuleFileParser.Problem(read.Rules) is { } problem ? (null, problem)
                : (read, null);
        }
        catch (JsonException ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>Reads a model's answer and finds the file of every sentence it quotes, or says why it cannot be used.</summary>
    /// <param name="answer">The answer: one JSON object, perhaps inside a code fence.</param>
    /// <param name="asked">The files it is about.</param>
    /// <remarks>
    /// One bad rule refuses the whole answer. A rule whose sentence is in none of the files was made up, and the rest of
    /// such an answer is no safer.
    /// </remarks>
    internal static (RuleAnswer? Answer, string? Problem) FromAnswer(string answer, IReadOnlyList<GuidanceText> asked)
    {
        int start = answer.IndexOf('{', StringComparison.Ordinal);
        int end = answer.LastIndexOf('}');
        if (start < 0 || end < start)
            return (null, "The answer holds no JSON object.");

        RuleAnswer? read;
        try
        {
            read = JsonSerializer.Deserialize<RuleAnswer>(answer.AsSpan(start, end - start + 1), ReviewRuleFileParser.Options);
        }
        catch (JsonException ex)
        {
            return (null, ex.Message);
        }

        if (read is null)
            return (null, "The answer is empty.");
        if (ReviewRuleFileParser.Problem(read.Rules) is { } problem)
            return (null, problem);

        (string File, string Text)[] texts = [.. asked.Select(file => (file.Path, Plain(file.Text)))];
        List<ReviewRule> rules = [];
        foreach (ReviewRule rule in read.Rules)
        {
            (RuleOrigin[] from, string? made) = Found(rule.Id, rule.From);
            if (made is not null)
                return (null, made);
            rules.Add(rule with { From = from });
        }

        List<CoveredStatement> covered = [];
        foreach (CoveredStatement one in read.Covered)
        {
            (RuleOrigin[] from, string? made) = Found(one.Id, one.From);
            if (made is not null)
                return (null, made);
            covered.Add(one with { From = from });
        }

        // A statement that is left to judgment changes nothing, so one that is quoted wrongly is only left out.
        return (new RuleAnswer { Rules = rules, Covered = covered, Judgment = [.. read.Judgment.SelectMany(one => FilesOf(one.Quote).Select(file => one with { File = file }))] }, null);

        (RuleOrigin[] From, string? Problem) Found(string id, IReadOnlyList<RuleOrigin> quoted)
        {
            if (quoted.Count == 0 || quoted.Any(one => string.IsNullOrWhiteSpace(one.Quote)))
                return ([], $"Rule '{id}' does not quote the sentence it comes from.");
            return quoted.FirstOrDefault(one => !FilesOf(one.Quote).Any()) is { } wrong
                ? ([], $"Rule '{id}' quotes a sentence that is not in the guidance: {wrong.Quote}")
                : ([.. quoted.SelectMany(one => FilesOf(one.Quote).Select(file => new RuleOrigin(one.Quote) { File = file })).Distinct()], null);
        }

        IEnumerable<string> FilesOf(string quote) => texts.Where(one => one.Text.Contains(Plain(quote), StringComparison.Ordinal)).Select(one => one.File);
    }

    private static string Plain(string text) => Spaces().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();
}

/// <summary>What a worker made of some guidance files.</summary>
internal sealed record RuleAnswer
{
    /// <summary>The rules, each with the sentences it comes from.</summary>
    public required IReadOnlyList<ReviewRule> Rules { get; init; }

    /// <summary>The sentences that say what a rule of the project already checks.</summary>
    public IReadOnlyList<CoveredStatement> Covered { get; init; } = [];

    /// <summary>The statements that are left to judgment.</summary>
    public IReadOnlyList<ReviewJudgment> Judgment { get; init; } = [];
}

/// <summary>Sentences that say what an existing rule already checks.</summary>
/// <param name="Id">The rule.</param>
/// <param name="From">The sentences.</param>
internal sealed record CoveredStatement(string Id, IReadOnlyList<RuleOrigin> From);
