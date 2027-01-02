using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Cli.Commands.Review;

/// <summary>Runs the tests and keeps the proof that they passed on exactly this code.</summary>
/// <remarks>The use case is <see cref="ITestProofService"/>; this command parses its options and renders what it returns.</remarks>
public sealed class ReviewTestProofCommand(ITestProofService service, IAnsiConsole console) : AsyncCommand<ReviewTestProofSettings>
{
    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, ReviewTestProofSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(settings);

        TestProofRequest request = new(settings.Path, settings.Config, context.Remaining.Raw) { BaseRef = settings.BaseRef, SkipMistakes = settings.SkipMistakes };
        ReviewCommandResult result = await service.RunAsync(request, cancellationToken).ConfigureAwait(false);
        return ReviewCommandOutput.Write(console, result, settings, "review test-proof", "Tests");
    }
}
