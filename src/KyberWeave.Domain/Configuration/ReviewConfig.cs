using System.Collections.ObjectModel;

namespace KyberWeave.Core.Configuration;

/// <summary>The paths a gate applies to, when it declares any.</summary>
/// <param name="Paths">PathGlob patterns; the gate applies when a changed path matches one.</param>
/// <remarks>
/// A gate without this runs unconditionally. The patterns are evaluated through
/// <c>KW-ARB-GATE-001</c>, so the runner and the Arbiter answer "does this gate apply"
/// from the same rule rather than from two implementations that can drift apart.
/// </remarks>
public sealed record ReviewGateAppliesWhen(IReadOnlyList<string> Paths);

/// <summary>One deterministic gate the host declares.</summary>
/// <param name="Id">Slug identifying the gate in findings and reports.</param>
/// <param name="Run">The command and its arguments, already split into argv.</param>
/// <param name="Blocking">Whether failing this gate blocks the change.</param>
/// <param name="TimeoutSeconds">Seconds to wait before the runner kills the process tree.</param>
/// <param name="Os"><c>windows</c> or <c>unix</c> to run only on that platform; null to run everywhere.</param>
/// <param name="WorkingDirectory">
/// Repository-relative directory the gate runs in; null means the repository root.
/// </param>
/// <param name="AppliesWhen">The paths the gate applies to, or null when it always runs.</param>
/// <remarks>
/// <see cref="Run"/> is a list, never a command line, because
/// <see cref="Processes.ProcessRunner"/> refuses a concatenated argument string and refuses
/// a shell. A host declaring gates therefore cannot express a pipeline, a redirect, or a
/// substitution — and neither can anything that later edits this configuration. The gate
/// vocabulary is exactly "run this program with these arguments", which is the whole
/// injection surface closed at the point the value is written.
/// </remarks>
public sealed record ReviewGate(
    string Id,
    IReadOnlyList<string> Run,
    bool Blocking = true,
    int TimeoutSeconds = 900,
    string? Os = null,
    string? WorkingDirectory = null,
    ReviewGateAppliesWhen? AppliesWhen = null)
{
    /// <summary>Glob patterns selecting the changed files the gate applies to; empty for every change.</summary>
    public IReadOnlyList<string> Include { get; init; } = [];

    /// <summary>
    /// Whether the gate also fails when its command exits zero but writes anything other than whitespace to
    /// standard output. For tools that report a problem by listing it and still exit zero, such as <c>gofmt -l</c>.
    /// </summary>
    public bool FailOnOutput { get; init; }

    /// <summary>
    /// Whether this gate runs the full product suite. Only the review council and CI may run it; see <c>FullSuiteGate</c>.
    /// </summary>
    public bool FullSuite { get; init; }

    /// <summary>
    /// Repository-relative paths the gate needs on disk before it can start, such as <c>dash/node_modules</c>.
    /// </summary>
    /// <remarks>
    /// A gate that declares a prerequisite and finds it absent does not start, so the missing install is reported
    /// as the missing dependency it is rather than through whatever module-not-found output the tool would print.
    /// The paths are deliberately not required to exist when the configuration loads: their absence is a fact
    /// about this machine, not about the configuration.
    /// </remarks>
    public IReadOnlyList<string> RequiresPaths { get; init; } = [];

    /// <summary>
    /// Whether the gate runs alongside the gates declared after it instead of holding them up.
    /// </summary>
    /// <remarks>
    /// The gate still starts at its place in the declared order, so everything declared before it has finished,
    /// and its result still sits at that place in the report. Only a gate that neither reads nor writes what the
    /// gates after it produce may set this: the runner does not check that.
    /// </remarks>
    public bool Concurrent { get; init; }
}

/// <summary>
/// One gate a developer agent runs against its own working tree before a reviewer sees the change.
/// </summary>
/// <param name="Id">Slug identifying the gate within its agent.</param>
/// <param name="Include">Glob patterns selecting the changed files the gate applies to.</param>
/// <param name="Os">
/// <c>windows</c> or <c>unix</c> to run only on that platform; null to run everywhere.
/// </param>
/// <param name="Run">
/// The verifying command, as argv. <c>{changed}</c>, <c>{task}</c> and <c>{tests}</c> stay literal here.
/// </param>
/// <param name="Fix">The command that applies the fix, as argv, with the same token rules as <see cref="Run"/>.</param>
/// <param name="Blocking">Whether a failing gate blocks the change.</param>
/// <param name="TimeoutSeconds">Seconds before the runner kills the process tree.</param>
/// <param name="WorkingDirectory">
/// Repository-relative directory the gate runs in; null means the repository root.
/// </param>
/// <remarks>
/// Like <see cref="ReviewGate"/>, both commands are argv lists and never a command line. The
/// runner expands the <c>{changed}</c>, <c>{task}</c> and <c>{tests}</c> tokens; this record only
/// carries them, so a token that would mean nothing where the operator put it is refused at the point
/// they wrote it.
/// </remarks>
public sealed record ReviewTaskGate(
    string Id,
    IReadOnlyList<string> Include,
    string? Os,
    IReadOnlyList<string> Run,
    IReadOnlyList<string> Fix,
    bool Blocking = true,
    int TimeoutSeconds = 900,
    string? WorkingDirectory = null)
{
    /// <summary>
    /// Whether the gate also fails when its command exits zero but writes anything other than whitespace to
    /// standard output. For tools that report a problem by listing it and still exit zero, such as <c>gofmt -l</c>.
    /// </summary>
    public bool FailOnOutput { get; init; }
}

/// <summary>The unit-coverage floor a change must clear.</summary>
/// <param name="FileLinePercent">Minimum line coverage across files.</param>
/// <param name="ClassLinePercent">Minimum line coverage across classes.</param>
public sealed record ReviewCoverage(double FileLinePercent = 0, double ClassLinePercent = 0)
{
    /// <summary>Whether the host declared a floor at all.</summary>
    public bool IsDeclared => FileLinePercent > 0 || ClassLinePercent > 0;
}

/// <summary>How much of a body has to match before a duplicate cluster is worth reporting.</summary>
/// <param name="MinimumLines">
/// Normalized lines a body must reach to be compared at all. Below this the matches are
/// guard clauses, one-line delegations, and property bodies — identical everywhere, and
/// evidence of nothing.
/// </param>
public sealed record ReviewDuplicates(int MinimumLines = 4)
{
    /// <summary>The threshold applied when a host declares none.</summary>
    public static ReviewDuplicates Default { get; } = new();
}

/// <summary>A finding the host has decided not to be told about again, for now.</summary>
/// <param name="Id">The finding identifier being suppressed.</param>
/// <param name="Reason">Why, stated by whoever suppressed it.</param>
/// <param name="Expires">The day the suppression stops applying.</param>
/// <remarks>
/// <see cref="Expires"/> is required and has no "never" value. A permanent suppression is
/// how a review system quietly stops reviewing: the reason ages out of everyone's memory
/// while the exemption stays. Forcing re-justification on a date is the cheapest available
/// defence against that.
/// </remarks>
public sealed record ReviewSuppression(string Id, string Reason, DateOnly Expires);

/// <summary>What a skeptic review needs before it starts, what it skips, and what it may cost.</summary>
public sealed record ReviewSkeptic
{
    /// <summary>The lowest severity the review reports. Checks that find only less are not run at all.</summary>
    public ReviewFixLevel MinimumSeverity { get; init; } = ReviewFixLevel.Minor;

    /// <summary>Whether a project with tests must prove that they passed on exactly the code under review.</summary>
    public bool RequireTestProof { get; init; } = true;

    /// <summary>The command <c>review test-proof</c> runs when it is given none.</summary>
    public IReadOnlyList<string> TestCommand { get; init; } = [];

    /// <summary>Whether the review lists the changed lines that no test ran.</summary>
    public bool Coverage { get; init; }

    /// <summary>Whether the review breaks the changed lines on purpose, in a copy, to see whether a test notices.</summary>
    public bool DeliberateMistakes { get; init; }

    /// <summary>The test projects that must notice a deliberate mistake, as globs; empty takes every unit test project that reaches the code.</summary>
    public IReadOnlyList<string> MistakeTestProjects { get; init; } = [];

    /// <summary>The most tokens one review may use, input and output together, by an estimate.</summary>
    public long MaxTokens { get; init; } = 30_000_000;

    /// <summary>
    /// The files and folders in which the project wrote its rules down, the most important first. An entry that starts
    /// with <c>!</c> leaves something out. Null takes the usual places.
    /// </summary>
    public IReadOnlyList<string>? RuleSources { get; init; }

    /// <summary>Whether <see cref="RuleSources"/> was not set, so that a place without a file is nothing to report.</summary>
    public bool HasUsualRuleSources { get; init; }

    /// <summary>The analysis tools the review runs on the code before and after the change.</summary>
    public IReadOnlyList<ReviewTool> Tools { get; init; } = [];
}

/// <summary>An analysis tool that writes its results in SARIF 2.1.0, the common format for them.</summary>
/// <param name="Id">The name it has in the report.</param>
/// <param name="Run">The command, one element per argument. It says with a placeholder where the tool writes its report.</param>
public sealed record ReviewTool(string Id, IReadOnlyList<string> Run)
{
    /// <summary>What a command writes in place of the file for the report.</summary>
    public const string ReportFile = "{report}";

    /// <summary>What a command writes in place of a folder, for a tool that writes several reports. Their names must end in <c>.sarif</c>.</summary>
    public const string ReportFolder = "{report-folder}";

    /// <summary>The changed files that make the review run the tool, as globs; empty takes any.</summary>
    public IReadOnlyList<string> Include { get; init; } = [];

    /// <summary>How long one run may take. A review takes two runs, and one when it knows the earlier results.</summary>
    public int TimeoutSeconds { get; init; } = 900;

    /// <summary>The exit codes of a run that worked. Some tools end with another code than 0 when they find something.</summary>
    public IReadOnlyList<int> ExitCodes { get; init; } = [0];

    /// <summary>The rules of the tool whose results are findings. Results of its other rules are only counted.</summary>
    public IReadOnlyList<string> Findings { get; init; } = [];
}

/// <summary>How hard the council and the verdict engine lean on a change.</summary>
/// <remarks>
/// A named preset over two thresholds, not a third mechanism: <see cref="ReviewPolicy.MinConfidence"/>
/// and <see cref="ReviewPolicy.MajorCountBlocks"/> remain the only numbers the engine reads, and a
/// host that declares either explicitly overrides the preset. Minor findings never block
/// at any level; strictness changes how many findings are heard and how few majors it takes to
/// request changes.
/// </remarks>
public enum ReviewStrictness
{
    /// <summary>Only high-confidence findings count, and several majors are needed to block.</summary>
    Lenient,

    /// <summary>The product default.</summary>
    Balanced,

    /// <summary>Lower-confidence findings count, and a single surviving major blocks.</summary>
    Strict
}

/// <summary>
/// How much of what a review finds is fixed in the run (<c>review.policy.fix-level</c>). Each level includes the ones
/// before it. It decides what is fixed, never what blocks: strictness, <c>major-count-blocks</c> and
/// <c>min-confidence</c> decide that.
/// </summary>
public enum ReviewFixLevel
{
    /// <summary>Failed blocking gates and critical findings: data loss, a security hole, corruption, a silent break in behaviour.</summary>
    Critical,

    /// <summary>Also major findings: the change is wrong or fails under conditions a normal user reaches; a comment or document statement that is wrong or misleading; a file or type placed against the documented structure.</summary>
    Major,

    /// <summary>The product default. Also minor findings: real but bounded, such as a narrow edge case, a missing test for a stated behaviour.</summary>
    Minor,

    /// <summary>Also nitpicks: purely stylistic points with no effect on how the application operates (formatting, wording preference, naming style).</summary>
    Nitpick
}

/// <summary>The rules the verdict engine may not decide for itself.</summary>
public sealed class ReviewPolicy
{
    /// <summary>The preset these thresholds came from.</summary>
    public ReviewStrictness Strictness { get; init; } = ReviewStrictness.Balanced;

    /// <summary>How many surviving major findings force changes to be requested.</summary>
    public int MajorCountBlocks { get; init; } = 3;

    /// <summary>The confidence below which a finding is treated as noise.</summary>
    public int MinConfidence { get; init; } = 7;

    /// <summary>Active finding suppressions.</summary>
    public IReadOnlyList<ReviewSuppression> Suppressions { get; init; } = [];

    /// <summary>The lowest severity a fix round takes (<c>review.policy.fix-level</c>).</summary>
    public ReviewFixLevel FixLevel { get; init; } = ReviewFixLevel.Minor;

    /// <summary>The level's name as the configuration spells it.</summary>
    public string FixLevelName => FixLevel switch
    {
        ReviewFixLevel.Critical => "critical",
        ReviewFixLevel.Major => "major",
        ReviewFixLevel.Minor => "minor",
        _ => "nitpick"
    };

    /// <summary>Product defaults for a host that declares no policy.</summary>
    public static ReviewPolicy ProductDefaults { get; } = new();

    /// <summary>The thresholds a strictness preset stands for.</summary>
    /// <param name="strictness">The preset.</param>
    public static ReviewPolicy ForStrictness(ReviewStrictness strictness) => strictness switch
    {
        ReviewStrictness.Lenient => new ReviewPolicy { Strictness = strictness, MinConfidence = 8, MajorCountBlocks = 5 },
        ReviewStrictness.Balanced => new ReviewPolicy { Strictness = strictness, MinConfidence = 7, MajorCountBlocks = 3 },
        ReviewStrictness.Strict => new ReviewPolicy { Strictness = strictness, MinConfidence = 5, MajorCountBlocks = 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(strictness), strictness, "Unknown strictness.")
    };
}

/// <summary>The <c>review:</c> host configuration.</summary>
public sealed class ReviewConfig
{
    /// <summary>The deterministic gates, in declaration order.</summary>
    public IReadOnlyList<ReviewGate> Gates { get; init; } = [];

    /// <summary>
    /// The gates each developer agent runs on its own change, keyed by agent slug, each list in
    /// declaration order. Empty when the host declares none.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ReviewTaskGate>> TaskGates { get; init; } =
        new ReadOnlyDictionary<string, IReadOnlyList<ReviewTaskGate>>(
            new Dictionary<string, IReadOnlyList<ReviewTaskGate>>(StringComparer.Ordinal));

    /// <summary>
    /// The gates a task runs in a given technology, keyed by technology name, each list in declaration order.
    /// Empty when the host declares none.
    /// </summary>
    /// <remarks>
    /// A task names one technology, so a host that keys its gates by technology keeps one list per
    /// technology rather than the same list copied under every agent that works in it.
    /// </remarks>
    public IReadOnlyDictionary<string, IReadOnlyList<ReviewTaskGate>> TechnologyGates { get; init; } =
        new ReadOnlyDictionary<string, IReadOnlyList<ReviewTaskGate>>(
            new Dictionary<string, IReadOnlyList<ReviewTaskGate>>(StringComparer.Ordinal));

    /// <summary>
    /// The host's mapping from a source glob to the fully qualified test classes that cover it, which the
    /// <c>{tests}</c> task-gate token expands through. Empty when the host declares none.
    /// </summary>
    /// <remarks>
    /// A declared entry is read before the file-name convention, because an operator who maps a source area
    /// knows which classes exercise it and a file name does not.
    /// </remarks>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TestMap { get; init; } =
        new ReadOnlyDictionary<string, IReadOnlyList<string>>(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal));

    /// <summary>The unit-coverage floor.</summary>
    public ReviewCoverage Coverage { get; init; } = new();

    /// <summary>The duplicate-detection threshold.</summary>
    public ReviewDuplicates Duplicates { get; init; } = ReviewDuplicates.Default;

    /// <summary>Maximum concurrent workers the ready-queue dispatcher may run.</summary>
    /// <remarks>
    /// Bounds MSBuild node and Roslyn server contention across parallel workers. The default
    /// of four keeps parallelism while giving each worker its own <c>obj/</c> tree through
    /// per-task artifacts paths; a host that names another value gets that value instead.
    /// </remarks>
    public int MaxConcurrentWorkers { get; init; } = 4;

    /// <summary>Seconds the review council may run its gates before the deadline stops them.</summary>
    /// <remarks>
    /// Read from <c>review.council-deadline-seconds</c>. It bounds only a <c>review gates --deadline</c> run, which
    /// the council passes: every gate still running at the deadline, and every gate not yet started, is reported as not run
    /// (<c>KW-REVIEW-039</c>) rather than failed, so the council returns a verdict on the evidence it has instead of
    /// waiting on a slow suite. Without <c>--deadline</c> no run deadline applies.
    /// </remarks>
    public int CouncilDeadlineSeconds { get; init; } = 600;

    /// <summary>The most gates a <c>review gates</c> run has running at one time.</summary>
    /// <remarks>
    /// Read from <c>review.parallelism</c>. Gates still start in declaration order and each waits for the one before
    /// it unless it is declared <c>concurrent</c>, so a host that declares none sees no change. The bound is on the
    /// gates in flight, concurrent or not: a host that marks several independent gates <c>concurrent</c> cannot
    /// pile them onto one machine's cores at once. Two matches one sequential gate beside one concurrent gate.
    /// </remarks>
    public int Parallelism { get; init; } = 2;

    /// <summary>The settings of the skeptic review.</summary>
    public ReviewSkeptic Skeptic { get; init; } = new();

    /// <summary>The rules the verdict engine may not override.</summary>
    public ReviewPolicy Policy { get; init; } = ReviewPolicy.ProductDefaults;

    /// <summary>
    /// Whether the end-of-run review council — the <c>code-reviewer</c> agent and its review-lens seats — runs.
    /// </summary>
    /// <remarks>
    /// The council is experimental and off unless <c>review.council.enabled: true</c>. This setting decides only
    /// whether the council runs: the per-task gates (<c>review.task-gates</c>), <c>FullSuiteGate</c> and
    /// <c>kyber-weave review gates</c> are unaffected.
    /// </remarks>
    public bool CouncilEnabled { get; init; }

    /// <summary>
    /// Non-fatal problems in the <c>review:</c> section, such as a key the loader does not know.
    /// The config still loads; the CLI reports each entry as a warning.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Product defaults for an unconfigured host.</summary>
    public static ReviewConfig ProductDefaults { get; } = new();
}
