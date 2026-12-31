namespace KyberWeave.Core.Arbiter;

/// <summary>The shipped Arbiter rule ids a source file reads by name.</summary>
public static class ArbiterRuleIds
{
    /// <summary>The rule that decides whether a changed path matches a gate's <c>applies-when.paths</c>.</summary>
    public const string GateSelect = "KW-ARB-GATE-001";

    /// <summary>The plan file is missing or unreadable.</summary>
    public const string PlanNotReadable = "KW-ARB-PARSE-005";

    /// <summary>A plan with no Tasks section, or no task that parsed: downstream readiness answers <c>no-tasks</c>.</summary>
    public const string NoTasks = "KW-ARB-PARSE-004";

    /// <summary><c>artifacts/arbiter/</c> is not ignored by git.</summary>
    public const string LogNotIgnored = "KW-ARB-LOG-001";

    /// <summary><c>kyber-weave-arbiter</c> is missing from <c>PATH</c>, or its version differs from the CLI's.</summary>
    public const string BinaryMissing = "KW-ARB-BIN-001";

    /// <summary>No plan, spec or todo index is declared, so the Read guard protects nothing.</summary>
    public const string GuardWithoutIndex = "KW-ARB-GUARD-001";

    /// <summary>
    /// Model targeting is on for a hooked target whose model targets file is missing, unreadable, or not
    /// the table the last Squad update wrote. Without a current file the model override is dropped without
    /// anyone seeing it.
    /// </summary>
    public const string ModelTargetsMissing = "KW-ARB-MODEL-001";

    /// <summary>
    /// The project enables Arbiter, and an installed harness is ungated for it: no project hook gates its
    /// dispatches and no live user-level hook does. The finding names the harness and carries its fix.
    /// </summary>
    public const string ProjectUngated = "KW-ARB-PROJECT-001";

    /// <summary>
    /// The global Squad receipt holds an Arbiter hook for a harness that <c>arbiter.global.targets</c> does
    /// not list, so <c>kyber-weave update</c> never refreshes that hook.
    /// </summary>
    public const string GlobalUnlisted = "KW-ARB-GLOBAL-001";
}
