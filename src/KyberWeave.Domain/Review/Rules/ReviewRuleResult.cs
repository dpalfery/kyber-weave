namespace KyberWeave.Domain.Review.Rules;

/// <summary>One place that breaks a rule.</summary>
/// <param name="Rule">The rule that is broken.</param>
/// <param name="Path">The repository-relative file.</param>
/// <param name="Line">The line; 1 when the whole file is the breach.</param>
/// <param name="Subject">What breaks it: a type, a member, a project or a file name.</param>
/// <param name="IsWholeFile">Whether the file's name is the breach, so no line of it is.</param>
public sealed record ReviewRuleBreach(ReviewRule Rule, string Path, int Line, string Subject, bool IsWholeFile = false);

/// <summary>What a run of the rules found.</summary>
/// <param name="Breaches">Every breach, in rule, path and line order.</param>
/// <param name="Remarks">What the person who keeps the rules should know: an exception nothing needs, a rule that covers no file, a file that could not be read.</param>
/// <param name="FilesRead">How many files were parsed.</param>
public sealed record ReviewRuleResult(
    IReadOnlyList<ReviewRuleBreach> Breaches,
    IReadOnlyList<string> Remarks,
    int FilesRead);
