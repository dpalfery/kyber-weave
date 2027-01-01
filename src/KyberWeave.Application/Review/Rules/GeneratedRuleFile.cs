using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using KyberWeave.Domain.Review.Rules;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Reads and writes the rules made from the review guidance, and checks a model's answer before it becomes one.</summary>
internal static partial class GeneratedRuleFile
{
    /// <summary>The fingerprint of a guidance text. The same text has the same fingerprint on every platform.</summary>
    /// <param name="guidance">The text of the guidance file.</param>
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

    /// <summary>Turns a model's answer into the file's content, or says why it cannot be used.</summary>
    /// <param name="answer">The answer: one JSON object, perhaps inside a code fence.</param>
    /// <param name="guidance">The guidance it was made from.</param>
    /// <remarks>
    /// One bad rule refuses the whole answer. A rule whose sentence is not in the guidance was made up, and the rest of
    /// such an answer is no safer.
    /// </remarks>
    internal static (GeneratedReviewRules? Rules, string? Problem) FromAnswer(string answer, string guidance)
    {
        int start = answer.IndexOf('{', StringComparison.Ordinal);
        int end = answer.LastIndexOf('}');
        if (start < 0 || end < start)
            return (null, "The answer holds no JSON object.");

        AnswerDocument? read;
        try
        {
            read = JsonSerializer.Deserialize<AnswerDocument>(answer.AsSpan(start, end - start + 1), ReviewRuleFileParser.Options);
        }
        catch (JsonException ex)
        {
            return (null, ex.Message);
        }

        if (read is null)
            return (null, "The answer is empty.");
        if (ReviewRuleFileParser.Problem(read.Rules) is { } problem)
            return (null, problem);

        string text = Plain(guidance);
        foreach (ReviewRule rule in read.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Quote))
                return (null, $"Rule '{rule.Id}' does not quote the sentence it comes from.");
            if (!text.Contains(Plain(rule.Quote), StringComparison.Ordinal))
                return (null, $"Rule '{rule.Id}' quotes a sentence that is not in the guidance: {rule.Quote}");
        }

        ReviewJudgment[] judgment = [.. read.Judgment.Where(one => text.Contains(Plain(one.Quote), StringComparison.Ordinal))];
        return (new GeneratedReviewRules(Fingerprint(guidance), read.Rules, judgment), null);
    }

    private static string Plain(string text) => Spaces().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    private sealed record AnswerDocument
    {
        public required IReadOnlyList<ReviewRule> Rules { get; init; }

        public IReadOnlyList<ReviewJudgment> Judgment { get; init; } = [];
    }
}
