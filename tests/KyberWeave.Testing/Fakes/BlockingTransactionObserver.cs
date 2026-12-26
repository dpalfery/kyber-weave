using KyberWeave.Core.Squad.Deployment;

namespace KyberWeave.Tests.Fakes;

/// <summary>Blocks inside one lifecycle step so a test can act while the transaction is active.</summary>
internal sealed class BlockingTransactionObserver(SquadTransactionStepKind blockedStep) :
    ISquadTransactionObserver,
    IDisposable
{
    /// <summary>Gets the signal set when the blocked step is reached.</summary>
    public ManualResetEventSlim Reached { get; } = new(false);

    /// <summary>Gets the signal the test sets to let the transaction continue.</summary>
    public ManualResetEventSlim Release { get; } = new(false);

    /// <inheritdoc />
    public void Dispose()
    {
        Reached.Dispose();
        Release.Dispose();
    }

    /// <inheritdoc />
    public void AfterStep(SquadTransactionStep step)
    {
        if (step.Kind != blockedStep)
            return;

        Reached.Set();
        Release.Wait();
    }
}
