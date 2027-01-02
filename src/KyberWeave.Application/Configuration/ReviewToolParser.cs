using System.Text.RegularExpressions;
using YamlDotNet.Core;

namespace KyberWeave.Core.Configuration;

/// <summary>Reads the analysis tools a project names under <c>review.skeptic.tools</c>.</summary>
internal static partial class ReviewToolParser
{
    private const string Where = "review.skeptic.tools";

    /// <summary>Checks each entry, so that a wrong one is refused here and not in the middle of a review.</summary>
    /// <param name="tools">The entries.</param>
    /// <exception cref="YamlException">An entry is wrong.</exception>
    internal static IReadOnlyList<ReviewTool> Parse(List<ReviewToolYaml> tools)
    {
        ReviewTool[] parsed = [.. tools.Select(Parse)];
        return parsed.GroupBy(tool => tool.Id, StringComparer.Ordinal).FirstOrDefault(same => same.Skip(1).Any()) is { } twice
            ? throw new YamlException($"{Where} declares '{twice.Key}' more than once.")
            : parsed;
    }

    private static ReviewTool Parse(ReviewToolYaml? tool)
    {
        if (tool?.Id is not { } id || !ConfigSlug.IsValid(id))
            throw new YamlException($"{Where} id '{tool?.Id}' is not a valid name. Use lowercase alphanumerics separated by single hyphens.");

        string where = $"{Where} '{id}'";
        if (tool.Run is not { Count: > 0 } run || run.Exists(string.IsNullOrWhiteSpace))
            throw new YamlException($"{where} needs a run command, as a list without empty entries.");
        if (run[0].IndexOfAny(['{', '}']) >= 0)
            throw new YamlException($"{where} has a brace in its program name '{run[0]}'. Write {ReviewTool.ReportFile} or {ReviewTool.ReportFolder} in an argument after it.");

        string[] tokens =
        [
            .. run.Skip(1).SelectMany(part => Token().Matches(part)).Select(token => token.Value).Where(token => !IsOfAShell(token)).Distinct(StringComparer.Ordinal)
        ];
        if (tokens.FirstOrDefault(token => token is not (ReviewTool.ReportFile or ReviewTool.ReportFolder)) is { } unknown)
            throw new YamlException($"{where} has unknown token '{unknown}' in run. Known tokens are {ReviewTool.ReportFile} and {ReviewTool.ReportFolder}.");
        if (tokens.Length == 0)
            throw new YamlException($"{where} must say where its report goes: write {ReviewTool.ReportFile} or {ReviewTool.ReportFolder} in an argument of run.");
        if (tokens.Length > 1)
            throw new YamlException($"{where} names both {ReviewTool.ReportFile} and {ReviewTool.ReportFolder}. Write only one of them, because a review must know whether one report is all.");
        if (tool.TimeoutSeconds is <= 0)
            throw new YamlException($"{where} timeout-seconds must be greater than zero.");
        if (tool.ExitCodes is { Count: 0 })
            throw new YamlException($"{where} exit-codes is an empty list. Name the exit codes of a run that worked, or remove the key.");
        if (tool.Findings?.Exists(string.IsNullOrWhiteSpace) == true)
            throw new YamlException($"{where} has an empty entry under findings.");

        ReviewTool defaults = new(id, run);
        return defaults with
        {
            Include = ReviewConfigParser.ParseInclude(tool.Include, where),
            TimeoutSeconds = tool.TimeoutSeconds ?? defaults.TimeoutSeconds,
            ExitCodes = tool.ExitCodes ?? defaults.ExitCodes,
            Findings = tool.Findings is null ? defaults.Findings : [.. tool.Findings.Select(rule => rule.Trim())]
        };
    }

    /// <summary>Whether a token is a variable of a shell, such as <c>${name}</c>. With a known token in it, the review would write a path there.</summary>
    private static bool IsOfAShell(string token) =>
        token.StartsWith("${", StringComparison.Ordinal) && token[2] != '{'
        && !token.Contains(ReviewTool.ReportFile, StringComparison.Ordinal) && !token.Contains(ReviewTool.ReportFolder, StringComparison.Ordinal);

    // Scripts have braces too, but mostly with more than one word between them.
    [GeneratedRegex(@"\$?\{+[A-Za-z][A-Za-z0-9_-]*\}+", RegexOptions.CultureInvariant)]
    private static partial Regex Token();
}
