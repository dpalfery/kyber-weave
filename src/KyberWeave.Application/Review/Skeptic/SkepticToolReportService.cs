using System.Globalization;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Review;
using KyberWeave.Domain.Review.Skeptic;

namespace KyberWeave.Application.Review.Skeptic;

/// <summary>Says which tools the workers of all reviews on this machine used.</summary>
/// <param name="log">Holds the counts.</param>
public sealed class SkepticToolReportService(SkepticToolLog log) : ISkepticToolReportService
{
    /// <inheritdoc />
    public ReviewCommandResult Report()
    {
        (int reviews, IReadOnlyList<SkepticToolUse> tools) = log.All();
        return new ReviewCommandResult(0, Epilogue: reviews == 0
            ? ["No review was counted on this machine yet."]
            :
            [
                string.Create(CultureInfo.InvariantCulture, $"REVIEWS: {reviews}"),
                string.Empty,
                .. tools.Select(one => one.Calls == 0
                    ? $"- `{one.Tool}`: never used"
                    : string.Create(CultureInfo.InvariantCulture, $"- `{one.Tool}`: {one.Calls}× in {one.Reviews} of {reviews}{(one.Failed > 0 ? $", {one.Failed} without an answer" : string.Empty)}"))
            ]);
    }
}
