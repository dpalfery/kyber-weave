using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Facts;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// The fake <see cref="IArbiterPlanReader"/> for a three-task plan that holds whichever task the dispatch names, each
/// owning its own file, so several tasks can be out at once. A prompt that names no task gets no plan facts.
/// </summary>
internal sealed class DispatchedTaskPlan : IArbiterPlanReader
{
    /// <inheritdoc/>
    public ArbiterFactSet Enrich(ArbiterFactSet facts, TriggerClassification classification) =>
        classification.Headers.TryGetValue("TASK", out string? task)
            ? facts
                .With("plan.exists", true, ArbiterFactLabel.Derived)
                .With("plan.tasks.count", 3, ArbiterFactLabel.Derived)
                .With("plan.development-mode", "standard", ArbiterFactLabel.Derived)
                .With("plan.task", task, ArbiterFactLabel.Derived)
                .With("plan.task.files", new List<string> { "src/" + task + ".cs" }, ArbiterFactLabel.Derived)
                .With("plan.task.depends-on", new List<string>(), ArbiterFactLabel.Derived)
                .With("plan.test-contract.row", "A failing test", ArbiterFactLabel.Derived)
            : facts;
}
