using KyberWeave.Core.Arbiter.ModelTargets;
using KyberWeave.Core.Arbiter.Rules;
using KyberWeave.Core.Diagnostics;

namespace KyberWeave.Core.Arbiter;

/// <summary>Which provider answers step-1 questions. The key never appears in configuration.</summary>
public enum ArbiterProviderKind
{
    /// <summary>No provider: step-1 rules answer undecidable (Req 19.1).</summary>
    None,

    /// <summary>The TypeSafe systemone API, self-hosted or at the pinned endpoint.</summary>
    Systemone,
}

/// <summary>Non-secret provider configuration: endpoint, model and latency budget.</summary>
/// <param name="Kind">The provider kind.</param>
/// <param name="Endpoint">The systemone base URL.</param>
/// <param name="Model">The pinned answering model.</param>
/// <param name="TimeoutMs">The per-call budget inside the hook latency budget.</param>
public sealed record ArbiterProviderConfig(
    ArbiterProviderKind Kind,
    string Endpoint,
    string Model,
    int TimeoutMs)
{
    /// <summary>Product default: no provider, pinned endpoint and model, 3s budget.</summary>
    public static ArbiterProviderConfig DefaultNone { get; } = new(
        ArbiterProviderKind.None, "https://api.typesafe.ai/v1", "jev-1.14.0", 3000);
}

/// <summary>
/// One <c>LENS-001</c> step-0 row: when every changed path matches one of
/// <see cref="NotApplicableWhenAllMatch"/>, the lens does not apply. Only path
/// conditions the lens's own Applicability section states may appear here;
/// every other lens defers to step 1.
/// </summary>
/// <param name="Lens">The lens name.</param>
/// <param name="NotApplicableWhenAllMatch">Changed paths all matching these skip the lens.</param>
public sealed record ArbiterLensPathEntry(string Lens, IReadOnlyList<string> NotApplicableWhenAllMatch);

/// <summary>Global scope settings under <c>arbiter.global</c>.</summary>
public sealed record ArbiterGlobalConfig(IReadOnlyList<string> Targets);

/// <summary>
/// The <c>arbiter.model-targeting</c> block: how the Arbiter routes work to a model tier.
/// </summary>
/// <param name="Mode">The targeting mode: <c>off</c>, <c>shadow</c> or <c>enforce</c>.</param>
/// <param name="DifficultyProfiles">The profile each difficulty (<c>easy</c>, <c>standard</c>, <c>hard</c>) resolves to.</param>
/// <param name="Ladder">The ordered profiles a retarget may climb, cheapest first.</param>
public sealed record ArbiterModelTargetingConfig(
    string Mode,
    IReadOnlyDictionary<string, string> DifficultyProfiles,
    IReadOnlyList<string> Ladder)
{
    /// <summary>The shipped defaults: shadow mode and the three developer tiers' profiles.</summary>
    public static ArbiterModelTargetingConfig Defaults { get; } = new(
        "shadow",
        TierProfiles.Default.DifficultyProfiles,
        TierProfiles.Default.Ladder);
}

/// <summary>The <c>arbiter.stores</c> block: size and retention limits for the Arbiter's stores.</summary>
/// <param name="MaxItemBytes">The largest single stored item, in bytes.</param>
/// <param name="RetainDays">How many days a stored item is kept.</param>
public sealed record ArbiterStoresConfig(int MaxItemBytes, int RetainDays)
{
    /// <summary>The shipped defaults: 16 KiB items kept for 14 days.</summary>
    public static ArbiterStoresConfig Defaults { get; } = new(16384, 14);
}

/// <summary>The <c>arbiter.comment-triage</c> block.</summary>
/// <param name="BotLogins">Logins of review bots whose comments the triage treats as bot output.</param>
public sealed record ArbiterCommentTriageConfig(IReadOnlyList<string> BotLogins)
{
    /// <summary>The shipped default: no bot logins.</summary>
    public static ArbiterCommentTriageConfig Defaults { get; } = new([]);
}

/// <summary>
/// The <c>arbiter.dispatch-budget</c> block: how long, and for how many tool calls, one developer or docs
/// dispatch may run before the worker guard stops it (<c>KW-ARB-BUDGET-001</c>).
/// </summary>
/// <param name="Minutes">Wall-clock minutes from the dispatch's first tool call.</param>
/// <param name="ToolCalls">Tool calls the dispatch may make.</param>
/// <param name="CallMinutes">
/// Minutes between two consecutive tool calls of the dispatch, where the earlier call started a process, past which
/// that call is taken to have hung: the guard sees only the start of each call, so the gap is the earlier call's run
/// time plus the model's own time. A call that starts no process (a read) cannot hang and is never judged. The guard
/// raises this to the longest timeout declared on any <c>review.task-gates</c> (or <c>review.technology-gates</c>)
/// entry, plus one minute for the model's turn, so a gate the repository allows to run is never called hung.
/// </param>
public sealed record ArbiterDispatchBudgetConfig(int Minutes, int ToolCalls, int CallMinutes = 5)
{
    /// <summary>The shipped defaults: 15 minutes or 150 tool calls, whichever comes first, and 5 minutes for one call.</summary>
    public static ArbiterDispatchBudgetConfig Defaults { get; } = new(15, 150, 5);

    /// <summary>
    /// The shipped budget for one review council seat (<c>arbiter.seat-budget</c>): 3 minutes or 30 tool calls, and
    /// 2 minutes for one call, so the slowest seat no longer sets the council's pace.
    /// </summary>
    public static ArbiterDispatchBudgetConfig SeatDefaults { get; } = new(3, 30, 2);
}

/// <summary>The <c>arbiter:</c> host configuration.</summary>
public sealed record ArbiterConfig
{
    /// <summary>Whether the Arbiter enforces anything. Squad renders hooks only when true.</summary>
    public bool Enabled { get; init; }

    /// <summary>Whether <c>arbiter.enabled</c> was explicitly set in the configuration.</summary>
    public bool? ExplicitlyEnabled { get; init; }

    /// <summary>
    /// The harnesses the Arbiter is off for in this scope (<c>arbiter.disabled-targets</c>), which <c>arbiter
    /// uninstall</c> records. Their dispatch hooks only insert the task prompt.
    /// </summary>
    public IReadOnlyList<string> DisabledTargets { get; init; } = [];

    /// <summary>Global scope configuration.</summary>
    public ArbiterGlobalConfig Global { get; init; } = new([]);

    /// <summary>Non-secret provider configuration.</summary>
    public ArbiterProviderConfig Provider { get; init; } = ArbiterProviderConfig.DefaultNone;

    /// <summary>Effective rules: shipped rules with host overrides applied, then host rules.</summary>
    public IReadOnlyList<ArbiterRule> Rules { get; init; } = [];

    /// <summary>The glob patterns that mark a path as a test file.</summary>
    public IReadOnlyList<string> TestFilePatterns { get; init; } = [];

    /// <summary>
    /// Each technology folder's <c>builds-on</c> parent, keyed by the technology whose standard names it. An event
    /// in the child technology is judged by that parent's rules too; see <c>ArbiterRuleScopes</c>.
    /// </summary>
    public IReadOnlyDictionary<string, string> RuleFolderParents { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The <c>LENS-001</c> step-0 per-lens path table.</summary>
    public IReadOnlyList<ArbiterLensPathEntry> LensPaths { get; init; } = [];

    /// <summary>
    /// The findings the host's rule folders raised when the configuration was read. A folder file that could not be
    /// parsed, or held a rule the Arbiter cannot use, is named here; the shipped rules are in force for that folder.
    /// <c>arbiter validate</c> and <c>arbiter doctor</c> report these.
    /// </summary>
    public IReadOnlyList<Diagnostic> RuleFolderFindings { get; init; } = [];

    /// <summary>The <c>arbiter.model-targeting</c> block.</summary>
    public ArbiterModelTargetingConfig ModelTargeting { get; init; } = ArbiterModelTargetingConfig.Defaults;

    /// <summary>The <c>arbiter.stores</c> block.</summary>
    public ArbiterStoresConfig Stores { get; init; } = ArbiterStoresConfig.Defaults;

    /// <summary>The <c>arbiter.comment-triage</c> block.</summary>
    public ArbiterCommentTriageConfig CommentTriage { get; init; } = ArbiterCommentTriageConfig.Defaults;

    /// <summary>The <c>arbiter.dispatch-budget</c> block.</summary>
    public ArbiterDispatchBudgetConfig DispatchBudget { get; init; } = ArbiterDispatchBudgetConfig.Defaults;

    /// <summary>The <c>arbiter.seat-budget</c> block: the budget of one <c>review-lens</c> or <c>review-triage</c> dispatch.</summary>
    public ArbiterDispatchBudgetConfig SeatBudget { get; init; } = ArbiterDispatchBudgetConfig.SeatDefaults;
}
