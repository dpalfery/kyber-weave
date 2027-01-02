namespace KyberWeave.Domain.Review.Rules;

/// <summary>One structure rule a project wrote down, checked without a model.</summary>
/// <remarks>
/// A rule names the files it covers and at least one thing those files may not do. Every list and pattern is data:
/// nothing in a rule file is ever run.
/// </remarks>
public sealed record ReviewRule
{
    /// <summary>The name the rule is reported under, unique in its file.</summary>
    public required string Id { get; init; }

    /// <summary>The reason for the rule, shown with every breach.</summary>
    public required string Why { get; init; }

    /// <summary>The paths the rule covers, as globs.</summary>
    public required IReadOnlyList<string> In { get; init; }

    /// <summary>Paths inside <see cref="In"/> that the rule leaves out.</summary>
    public IReadOnlyList<string> NotIn { get; init; } = [];

    /// <summary>How serious a breach is: <c>critical</c>, <c>major</c>, <c>minor</c> or <c>nitpick</c>.</summary>
    public string Severity { get; init; } = "major";

    /// <summary>The breaches the project accepts, each with its reason.</summary>
    public IReadOnlyList<ReviewRuleExemption> Except { get; init; } = [];

    /// <summary>A pattern no file name may match.</summary>
    public string? FileNamesForbidden { get; init; }

    /// <summary>The only kinds of type a file may declare, such as <c>interface</c>.</summary>
    public IReadOnlyList<string>? TypesAllowed { get; init; }

    /// <summary>A pattern no declared type's name may match.</summary>
    public string? TypeNamesForbidden { get; init; }

    /// <summary>Modifiers no declared type may carry, such as <c>sealed</c>.</summary>
    public IReadOnlyList<string>? ModifiersForbidden { get; init; }

    /// <summary>Whether the type checks of this rule look at public types only.</summary>
    public bool PublicOnly { get; init; }

    /// <summary>Members the code may not use, such as <c>DateTime.Now</c>, <c>File.*</c> or <c>new Random</c>.</summary>
    public IReadOnlyList<string>? UsesForbidden { get; init; }

    /// <summary>Namespaces or modules the code may not import, with everything below them.</summary>
    public IReadOnlyList<string>? ImportsForbidden { get; init; }

    /// <summary>Projects or packages a project file may not reference.</summary>
    public IReadOnlyList<string>? ReferencesForbidden { get; init; }

    /// <summary>The only projects a project file may reference. Packages are not affected.</summary>
    public IReadOnlyList<string>? ReferencesAllowed { get; init; }

    /// <summary>A pattern no text in quotes may match.</summary>
    public string? TextForbidden { get; init; }

    /// <summary>Whether an injected service that is optional, and so falls back without a word, is a breach.</summary>
    public bool OptionalServicesForbidden { get; init; }

    /// <summary>The sentences a generated rule was made from, one for each place that says it; empty for a rule a person wrote.</summary>
    public IReadOnlyList<RuleOrigin> From { get; init; } = [];
}

/// <summary>A sentence that a rule was made from.</summary>
/// <param name="Quote">The sentence, word for word.</param>
public sealed record RuleOrigin(string Quote)
{
    /// <summary>The repository-relative file it is in.</summary>
    public string File { get; init; } = string.Empty;
}

/// <summary>A breach the project accepts.</summary>
/// <param name="Name">What is accepted: the name the breach is reported with, or the path of its file.</param>
/// <param name="Why">Why it is accepted.</param>
public sealed record ReviewRuleExemption(string Name, string Why);

/// <summary>The rules of one file, or the reason the file was refused.</summary>
/// <param name="Rules">The rules, empty when the file was refused.</param>
/// <param name="Problem">What is wrong with the file, or null.</param>
public sealed record ReviewRuleFile(IReadOnlyList<ReviewRule> Rules, string? Problem);
