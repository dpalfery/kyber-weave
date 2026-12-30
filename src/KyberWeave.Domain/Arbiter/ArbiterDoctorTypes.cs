using KyberWeave.Core.Arbiter;

namespace KyberWeave.Domain.Arbiter;

/// <summary>How one <c>arbiter doctor</c> line is marked.</summary>
public enum ArbiterDoctorStatus
{
    /// <summary>The check passed.</summary>
    Ok,

    /// <summary>The check found something the operator should fix.</summary>
    Warn,

    /// <summary>Information only: nothing is wrong, so there is nothing to suppress.</summary>
    Info,
}

/// <summary>One line of the doctor's check output, formatted by the host.</summary>
/// <param name="Status">The mark the line carries.</param>
/// <param name="Subject">The thing checked, such as <c>Key</c>, or null for a line with no subject.</param>
/// <param name="RuleId">The finding's rule id, or null when the line carries none.</param>
/// <param name="Message">What the check found, with no markup.</param>
public sealed record ArbiterDoctorLine(
    ArbiterDoctorStatus Status,
    string? Subject,
    string? RuleId,
    string Message);

/// <summary>One target in the global scope, with the reason its hook is enforced or degraded.</summary>
/// <param name="Label">The harness name the operator knows it by.</param>
/// <param name="Reason">The reason the global wiring gives, such as <c>enforced-global</c>.</param>
public sealed record ArbiterDoctorScopeTarget(string Label, string Reason);

/// <summary>What one <c>arbiter doctor</c> run found.</summary>
/// <param name="ArbiterEnabled">Whether the project enables the Arbiter.</param>
/// <param name="GlobalTargets">The global scope's targets, in registry order.</param>
/// <param name="Gating">The per-harness gating rows the host prints for the project scope.</param>
/// <param name="Lines">The check lines, in the order they are printed.</param>
public sealed record ArbiterDoctorReport(
    bool ArbiterEnabled,
    IReadOnlyList<ArbiterDoctorScopeTarget> GlobalTargets,
    HarnessGatingReport Gating,
    IReadOnlyList<ArbiterDoctorLine> Lines);
