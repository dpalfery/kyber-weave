using KyberWeave.Core.Configuration;

namespace KyberWeave.Domain.Review.Skeptic;

/// <summary>What one worker of a review is asked.</summary>
public enum SkepticPart
{
    /// <summary>Make structure rules from the changed review guidance.</summary>
    Rules,

    /// <summary>Find where each promise of the intent is kept.</summary>
    Promises,

    /// <summary>Read changed product code.</summary>
    Code,

    /// <summary>Judge the tests.</summary>
    Tests,

    /// <summary>Check what the documents say.</summary>
    Documents,

    /// <summary>Try to disprove what the others reported.</summary>
    Settle,

    /// <summary>Write scripts that show the serious findings.</summary>
    Prove
}

/// <summary>Where a review stands.</summary>
public enum SkepticStage
{
    /// <summary>The workers read the change.</summary>
    Reading,

    /// <summary>What they reported is being settled.</summary>
    Settling,

    /// <summary>The serious findings are being proven.</summary>
    Proving,

    /// <summary>The report is written.</summary>
    Done
}

/// <summary>One assignment.</summary>
/// <param name="Name">Its name, which is also the name of its files.</param>
/// <param name="Part">What it asks.</param>
/// <param name="Items">What the answer must name: files, promises, pairs or findings.</param>
/// <param name="Size">How many characters the assignment has.</param>
public sealed record SkepticJob(string Name, SkepticPart Part, IReadOnlyList<string> Items, int Size)
{
    /// <summary>Whether the worker was already asked a second time.</summary>
    public bool IsRepeated { get; init; }
}

/// <summary>One thing the change was asked to do.</summary>
/// <param name="Id">Its number, such as <c>P3</c>.</param>
/// <param name="Text">What was asked, in the words of the intent.</param>
public sealed record SkepticPromise(string Id, string Text);

/// <summary>A review that is under way, as it is kept in its work folder between two commands.</summary>
/// <param name="Root">The repository root.</param>
/// <param name="Request">The options of the review.</param>
/// <param name="Code">The <see cref="CodeFingerprint.Id"/> of the code under review.</param>
/// <param name="Settings">The settings it started with.</param>
/// <param name="Stage">Where it stands.</param>
/// <param name="Jobs">The assignments of this stage.</param>
public sealed record SkepticReviewState(
    string Root, SkepticRequest Request, string Code, ReviewSkeptic Settings, SkepticStage Stage, IReadOnlyList<SkepticJob> Jobs)
{
    /// <summary>The commit the change starts from.</summary>
    public string BaseCommit { get; init; } = string.Empty;

    /// <summary>The project's review guidance as it was when the review started, or null.</summary>
    public string? Guidance { get; init; }

    /// <summary>Whether someone wrote down what was asked.</summary>
    public bool HasIntent { get; init; }

    /// <summary>The promises of the intent.</summary>
    public IReadOnlyList<SkepticPromise> Promises { get; init; } = [];

    /// <summary>The pairs of methods someone must judge. The first one is <c>S1</c>.</summary>
    public IReadOnlyList<SimilarMethods> Similar { get; init; } = [];

    /// <summary>What the workers reported, by number. The first one is <c>F001</c>.</summary>
    public IReadOnlyList<SkepticFinding> Reports { get; init; } = [];

    /// <summary>What counts: found by code, or settled.</summary>
    public IReadOnlyList<SkepticFinding> Findings { get; init; } = [];

    /// <summary>What was settled but is not proven.</summary>
    public IReadOnlyList<SkepticFinding> Opinions { get; init; } = [];

    /// <summary>What was reported and shown to be wrong.</summary>
    public IReadOnlyList<string> Dropped { get; init; } = [];

    /// <summary>What the scripts did that ran in the closed box.</summary>
    public IReadOnlyList<ScriptRun> Runs { get; init; } = [];

    /// <summary>The checks the workers did by hand and a tool could do.</summary>
    public IReadOnlyList<string> Wishes { get; init; } = [];

    /// <summary>What was not done.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>What a reader must know about the review.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>What <c>review skeptic start</c> was asked.</summary>
/// <param name="Review">The options of the review.</param>
/// <param name="Intent">The requirement, as text or as the path of a file, or null when nothing is written down.</param>
/// <param name="HasNoIntent">Whether the caller says that nothing is written down.</param>
public sealed record SkepticStartRequest(SkepticRequest Review, string? Intent, bool HasNoIntent);

/// <summary>What one script did in the closed box.</summary>
/// <param name="Script">The name of the script file.</param>
/// <param name="Output">What it printed, or why it did not run.</param>
/// <param name="HasRun">Whether it ran to its end.</param>
public sealed record ScriptRun(string Script, string Output, bool HasRun);
