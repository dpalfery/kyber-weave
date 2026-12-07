namespace KyberDash.Application.Tests.Fakes;

/// <summary>A clock a test moves by hand.</summary>
/// <param name="now">The time the clock starts at.</param>
internal sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset current = now;

    /// <summary>Moves the clock forward.</summary>
    /// <param name="by">How far to move it.</param>
    public void Advance(TimeSpan by) => current += by;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => current;
}
