using KyberWeave.Core.Arbiter.Plans;

namespace KyberWeave.Domain.Arbiter;

/// <summary>One plan file, parsed, with the execution digest a task file records.</summary>
/// <param name="ResolvedPath">The absolute path the plan was read from.</param>
/// <param name="Document">What the parser understood.</param>
/// <param name="Digest">The execution digest, or null when the parse dropped content or found no task.</param>
public sealed record ArbiterPlanRead(string ResolvedPath, PlanDocument Document, string? Digest);
