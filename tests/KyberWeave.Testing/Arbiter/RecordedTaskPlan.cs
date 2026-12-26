using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Facts;
using KyberWeave.Contracts.Repositories;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// The fake <see cref="IArbiterPlanReader"/> for a complete three-task plan whose dispatched task is <c>T2</c>, so no
/// rule fires for a missing plan fact.
/// </summary>
/// <param name="difficulty">The rating the plan records for the task, or null when it records none.</param>
internal sealed class RecordedTaskPlan(string? difficulty = null) : IArbiterPlanReader
{
    /// <inheritdoc/>
    public ArbiterFactSet Enrich(ArbiterFactSet facts, TriggerClassification classification)
    {
        ArbiterFactSet recorded = facts
            .With("plan.exists", true, ArbiterFactLabel.Derived)
            .With("plan.tasks.count", 3, ArbiterFactLabel.Derived)
            .With("plan.development-mode", "standard", ArbiterFactLabel.Derived)
            .With("plan.task", "T2", ArbiterFactLabel.Derived)
            .With("plan.task.skills", new List<string> { "dev-medium" }, ArbiterFactLabel.Derived)
            .With("plan.task.files", new List<string> { "src/A.cs" }, ArbiterFactLabel.Derived)
            .With("plan.task.depends-on", new List<string>(), ArbiterFactLabel.Derived)
            .With("plan.test-contract.row", "A failing test", ArbiterFactLabel.Derived);
        return difficulty is null
            ? recorded
            : recorded.With("plan.task.difficulty", difficulty, ArbiterFactLabel.Derived);
    }
}
