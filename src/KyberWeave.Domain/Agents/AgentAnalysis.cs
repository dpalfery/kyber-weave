using KyberWeave.Core.Diagnostics;

namespace KyberWeave.Domain.Agents;

/// <summary>The findings of an agent definition run, or the reason the harness filter was refused.</summary>
/// <param name="Report">Every finding, including the refusal.</param>
/// <param name="FilterRefused">Whether the <c>--harness</c> value named no harness, so nothing was loaded.</param>
public sealed record AgentAnalysis(DiagnosticReport Report, bool FilterRefused);
