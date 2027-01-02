using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Contracts.Services;

/// <summary>Runs a project's tests and keeps the proof that they passed on exactly this code.</summary>
public interface ITestProofService
{
    /// <summary>Runs the tests, and saves a receipt only when they ran, all passed and the code stayed the same.</summary>
    /// <param name="request">The options the command parsed.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    Task<ReviewCommandResult> RunAsync(TestProofRequest request, CancellationToken cancellationToken = default);

    /// <summary>Whether the saved receipt is for the code as it is.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="code">The code as it is.</param>
    TestProofState Read(string root, CodeFingerprint code);
}
