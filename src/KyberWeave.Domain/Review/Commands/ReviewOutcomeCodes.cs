namespace KyberWeave.Core.Review;

/// <summary>Rule identifiers for individual gate outcomes.</summary>
public static class ReviewGateOutcome
{
    /// <summary>A gate that succeeded.</summary>
    public const string Passed = "KW-REVIEW-021";

    /// <summary>A gate that did not succeed.</summary>
    public const string Failed = "KW-REVIEW-022";

    /// <summary>A gate that does not apply to the change and was not executed.</summary>
    public const string NotApplicable = ReviewDiagnosticCodes.GateSkipped;
}

/// <summary>Rule identifiers for duplicate-detection outcomes.</summary>
public static class ReviewDuplicateOutcome
{
    /// <summary>No CodeGraph index was available, so the gate produced no evidence.</summary>
    public const string NoIndex = "KW-REVIEW-030";

    /// <summary>A set of symbols sharing one body.</summary>
    public const string Cluster = "KW-REVIEW-031";

    /// <summary>The index disagrees with the working tree.</summary>
    public const string StaleIndex = "KW-REVIEW-032";
}

/// <summary>Rule identifiers for the suppression scan.</summary>
public static class ReviewSuppressionOutcome
{
    /// <summary>A suppression the change added without stating a reason.</summary>
    public const string NoReason = "KW-REVIEW-036";

    /// <summary>The change could not be read, so no line was scanned.</summary>
    public const string ChangeUnreadable = "KW-REVIEW-037";

    /// <summary>The change adds a scanner ignore or edits a scanner's configuration, for a reviewer to judge.</summary>
    public const string ScannerException = "KW-REVIEW-064";

    /// <summary>An untracked file was too large or could not be opened, so its lines were not scanned.</summary>
    public const string UntrackedNotScanned = "KW-REVIEW-065";
}

/// <summary>Rule identifiers for the project's own structure rules.</summary>
public static class ReviewRuleOutcome
{
    /// <summary>A place that breaks one of the project's rules.</summary>
    public const string Breach = "KW-REVIEW-074";

    /// <summary>A rule file that could not be used, so none of its rules was checked.</summary>
    public const string RuleFileRefused = "KW-REVIEW-075";

    /// <summary>Something the person who keeps the rules should know: an unused exception, a rule without files, a file that was not checked.</summary>
    public const string Remark = "KW-REVIEW-068";

    /// <summary>The change edits the rules or the review guidance it is judged by.</summary>
    public const string RulesEdited = "KW-REVIEW-069";

    /// <summary>The change could not be read, so nothing was checked.</summary>
    public const string ChangeUnreadable = "KW-REVIEW-070";
}

/// <summary>Rule identifiers for the skeptic review.</summary>
public static class ReviewSkepticOutcome
{
    /// <summary>The project has tests, and nothing proves that they passed on exactly this code.</summary>
    public const string NoTestProof = "KW-REVIEW-071";

    /// <summary>The review could not start: nothing changed, or something it was given cannot be read.</summary>
    public const string CannotStart = "KW-REVIEW-072";

    /// <summary>A part of the review did not finish, so the report says which.</summary>
    public const string Unfinished = "KW-REVIEW-073";
}
