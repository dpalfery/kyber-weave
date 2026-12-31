using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Model;

namespace KyberWeave.Core.Squad.Rendering;

/// <summary>Parameters for a Squad render execution.</summary>
/// <param name="SourceDirectory">The canonical Squad source tree to render.</param>
/// <param name="Targets">The harness targets to render for.</param>
/// <param name="Scope">Whether the output is project-relative or global.</param>
/// <param name="UserScopeDirectory">The Kyber-Weave app-data directory, not a harness root.</param>
/// <param name="TranslationMode">The translation mode for lossy targets.</param>
/// <param name="ModelPresets">
/// Optional model presets to apply per target during rendering.
/// </param>
/// <param name="PreloadedSource">
/// Optional in-memory canonical source, avoiding disk reads when provided.
/// </param>
/// <param name="OperatorChannelEnvironment">
/// The operator channel's environment variables by name, or null for the input reader to read them.
/// </param>
/// <param name="Arbiter">
/// Optional Arbiter enforcement settings; hooks render only when enabled and project-scoped.
/// </param>
/// <param name="DiskInputs">
/// What a render reads from the Squad source tree and the user's Copilot config, read before the render by the host
/// so a renderer stays a pure function of its request. A request with no preloaded source and no inputs cannot render.
/// </param>
/// <param name="WorkerRoster">
/// The host's <c>worker-roster</c>, or null for the default. Under <c>tiered</c> a rendered agent's
/// <c>delegates-to</c> leaves out every agent that declares the <c>technology</c> roster, so the technology
/// developers are not offered to a run that cannot dispatch them. Any other value renders unchanged.
/// </param>
/// <param name="DocsServerCommand">
/// The absolute path of <c>kyber-weave-mcp</c> as PATH names it, or null when the host found none. A global render
/// whose target launches the documentation server by a command line (Antigravity) uses it as that command; a
/// project render and a null value use the bare name, because a machine path in a committed file breaks every
/// other clone.
/// </param>
/// <remarks>
/// <see cref="UserScopeDirectory"/> is the Kyber-Weave app-data directory, so it cannot tell a renderer where a
/// harness reads its global agents from. The global root resolver that answers that is passed to the render call
/// beside this request, and every site that renders for deployment or comparison must pass the same one.
/// </remarks>
public sealed record SquadRenderRequest(
    string SourceDirectory,
    IReadOnlyList<SquadTarget> Targets,
    SquadDeploymentScope Scope,
    string? UserScopeDirectory = null,
    string TranslationMode = "best-effort",
    IReadOnlyDictionary<SquadTarget, SquadModelPreset>? ModelPresets = null,
    SquadSource? PreloadedSource = null,
    IReadOnlyDictionary<string, string?>? OperatorChannelEnvironment = null,
    SquadArbiterWiring? Arbiter = null,
    SquadRenderDiskInputs? DiskInputs = null,
    string? WorkerRoster = null,
    string? DocsServerCommand = null)
{
    /// <summary>
    /// Convenience constructor applying a single <see cref="SquadModelPreset"/> across all requested targets.
    /// </summary>
    public SquadRenderRequest(
        string SourceDirectory,
        IReadOnlyList<SquadTarget> Targets,
        SquadDeploymentScope Scope,
        SquadModelPreset? ModelPresets)
        : this(
            SourceDirectory,
            Targets,
            Scope,
            null,
            "best-effort",
            ModelPresets is null ? null : Targets.ToDictionary(static target => target, _ => ModelPresets))
    {
    }
}
