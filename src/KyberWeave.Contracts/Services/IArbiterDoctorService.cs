using KyberWeave.Core.Diagnostics;
using KyberWeave.Domain.Arbiter;

namespace KyberWeave.Contracts.Services;

/// <summary>Diagnoses the host's Arbiter installation without writing anything.</summary>
public interface IArbiterDoctorService
{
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

    /// <summary>
    /// Runs every check and reports findings without blocking a thread: the repository root, the key and the git
    /// ignore check are awaited rather than waited on. A malformed override still leaves the product defaults to
    /// diagnose, so one bad file never hides the remaining checks. Writes nothing.
    /// </summary>
    /// <param name="repositoryPath">The repository path the command was pointed at.</param>
    /// <param name="configFile">The <c>--config</c> path, or null.</param>
    /// <param name="report">Receives the findings.</param>
    /// <param name="cancellationToken">Cancels the git run, the credential-store lookup and kills the process tree.</param>
    /// <returns>What the run found, for the host to print.</returns>
    Task<ArbiterDoctorReport> InspectAsync(
        string repositoryPath,
        string? configFile,
        DiagnosticReport report,
        CancellationToken cancellationToken = default);
}
