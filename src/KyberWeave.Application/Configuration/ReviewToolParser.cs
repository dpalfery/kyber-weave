using YamlDotNet.Core;

namespace KyberWeave.Core.Configuration;

/// <summary>Reads the analysis tools a project names under <c>review.skeptic.tools</c>.</summary>
internal static class ReviewToolParser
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
        if (!run.Skip(1).Any(part => part.Contains(ReviewTool.ReportFile, StringComparison.Ordinal) || part.Contains(ReviewTool.ReportFolder, StringComparison.Ordinal)))
            throw new YamlException($"{where} must say where its report goes: write {ReviewTool.ReportFile} or {ReviewTool.ReportFolder} in an argument of run.");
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
            Findings = tool.Findings ?? defaults.Findings
        };
    }
}
