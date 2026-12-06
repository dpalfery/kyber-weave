using KyberDash.Application;
using KyberDash.Contracts.Repositories;
using Xunit;

namespace KyberDash.Application.Tests.Otlp;

/// <summary>Unit tests for <see cref="ClaudeRequestBodyMatcher"/>, the rule that picks the model call a request body belongs to.</summary>
public class ClaudeRequestBodyMatcherTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);

    /// <summary>The call the log names wins even when another call starts nearer.</summary>
    [Fact]
    public void Select_PrefersTheCallTheLogNames()
    {
        StoredModelCallCandidate named = Span("named", At.AddSeconds(-1.5));
        StoredModelCallCandidate nearer = Span("nearer", At.AddMilliseconds(-1));

        StoredModelCallCandidate? chosen = ClaudeRequestBodyMatcher.Select("named", At, [nearer, named]);

        Assert.Equal("named", chosen?.RecordId);
    }

    /// <summary>With no named call, the call that started nearest the log wins.</summary>
    [Fact]
    public void Select_TakesTheNearestStart()
    {
        StoredModelCallCandidate far = Span("far", At.AddMilliseconds(-900));
        StoredModelCallCandidate near = Span("near", At.AddMilliseconds(-2));

        Assert.Equal("near", ClaudeRequestBodyMatcher.Select("tool-span", At, [far, near])?.RecordId);
    }

    /// <summary>A call that started more than two seconds from the log is outside the window.</summary>
    [Theory]
    [InlineData(-2001)]
    [InlineData(2001)]
    public void Select_ExcludesACallOutsideTheWindow(int offsetMs)
    {
        Assert.Null(ClaudeRequestBodyMatcher.Select(null, At, [Span("c", At.AddMilliseconds(offsetMs))]));
    }

    /// <summary>The window edge itself is inside.</summary>
    [Fact]
    public void Select_IncludesACallExactlyAtTheWindowEdge()
    {
        Assert.Equal("c", ClaudeRequestBodyMatcher.Select(null, At, [Span("c", At.AddSeconds(-2))])?.RecordId);
    }

    /// <summary>A call that had already ended when the log was written is not a candidate.</summary>
    [Fact]
    public void Select_ExcludesACallThatHadAlreadyEnded()
    {
        StoredModelCallCandidate ended = Span("ended", At.AddMilliseconds(-1500), durationMs: 500);

        Assert.Null(ClaudeRequestBodyMatcher.Select(null, At, [ended]));
    }

    /// <summary>A call with no known end is not excluded: unknown is not an instant.</summary>
    [Fact]
    public void Select_KeepsACallWithNoKnownEnd()
    {
        Assert.Equal("open", ClaudeRequestBodyMatcher.Select(null, At, [Span("open", At.AddMilliseconds(-100), durationMs: null)])?.RecordId);
    }

    /// <summary>Two calls at the same distance are no match: the rule never guesses.</summary>
    [Fact]
    public void Select_ReturnsNothingOnATie()
    {
        StoredModelCallCandidate before = Span("before", At.AddMilliseconds(-5));
        StoredModelCallCandidate after = Span("after", At.AddMilliseconds(5));

        Assert.Null(ClaudeRequestBodyMatcher.Select(null, At, [before, after]));
    }

    /// <summary>A log-derived call is stamped when it ended, so its start is its stamp less its duration.</summary>
    [Fact]
    public void Select_ReadsALogDerivedCallsStartFromItsDuration()
    {
        // Stamped 3 s after the log (the call ended then); it started 1 s before the log.
        StoredModelCallCandidate logDerived = new("log-call", null, null, At.AddSeconds(3), EndedAt: null, ReportedDurationMs: 4000);
        StoredModelCallCandidate previous = Span("previous", At.AddMilliseconds(-1900), durationMs: 5000);

        Assert.Equal("log-call", ClaudeRequestBodyMatcher.Select(null, At, [previous, logDerived])?.RecordId);
    }

    /// <summary>A log-derived call that ended before the log is excluded.</summary>
    [Fact]
    public void Select_ExcludesALogDerivedCallThatEndedBeforeTheLog()
    {
        StoredModelCallCandidate logDerived = new("log-call", null, null, At.AddMilliseconds(-100), EndedAt: null, ReportedDurationMs: 500);

        Assert.Null(ClaudeRequestBodyMatcher.Select(null, At, [logDerived]));
    }

    /// <summary>No candidates is no match.</summary>
    [Fact]
    public void Select_WithNoCandidates_ReturnsNothing()
    {
        Assert.Null(ClaudeRequestBodyMatcher.Select("named", At, []));
    }

    private static StoredModelCallCandidate Span(string id, DateTimeOffset start, long? durationMs = 10_000) => new(
        id,
        SessionKey: "s",
        TraceId: "t",
        StartedAt: start,
        EndedAt: durationMs is null ? null : start.AddMilliseconds(durationMs.Value),
        ReportedDurationMs: durationMs);
}
