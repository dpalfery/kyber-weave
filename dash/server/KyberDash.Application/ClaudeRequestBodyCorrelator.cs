using System.Globalization;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Harnesses.Claude;
using KyberDash.Data.Harnesses.Otlp;
using KyberDash.Domain;

namespace KyberDash.Application;

/// <summary>
/// Holds parsed Claude Code request bodies and attaches each to the model call it was sent for, whichever
/// arrives first. A body stays held for a fixed time from receipt, so it can move to a better call when a
/// nearer call's span arrives later, and is attached again when a repeated span export rewrites its call.
/// State is in memory and bounded; a restart loses held bodies, and the calls keep their counts.
/// </summary>
/// <remarks>Not thread-safe: the owning writer calls it under its flush lock.</remarks>
public sealed class ClaudeRequestBodyCorrelator
{
    /// <summary>How long a body is held, from the time it was received.</summary>
    public static readonly TimeSpan DefaultHoldFor = TimeSpan.FromMinutes(15);

    /// <summary>Default most bodies held at once.</summary>
    public const int DefaultMaxHeldBodies = 256;

    /// <summary>Default most bytes of body text held at once, counted as two bytes per character.</summary>
    public const long DefaultMaxHeldBytes = 128L * 1024 * 1024;

    private const string UnmatchedReason =
        "The Claude Code request body matched no model call: no call of its trace or session started within two seconds of it before it ended.";

    private const string LostReason =
        "The Claude Code request body lost its model call to a later request body that claimed the same call.";

    private const string EvictedSuffix = " It was dropped early because too many request bodies were held at once.";

    private readonly IRequestContentStore store;
    private readonly TimeProvider time;
    private readonly TimeSpan holdFor;
    private readonly int maxHeldBodies;
    private readonly long maxHeldBytes;
    private readonly List<HeldBody> held = [];
    private long heldBytes;

    /// <summary>Creates a correlator over <paramref name="store"/>.</summary>
    /// <param name="store">Store that lists candidate calls and attaches content.</param>
    /// <param name="time">Clock the hold time is measured on.</param>
    /// <param name="holdFor">How long a body is held from receipt; defaults to <see cref="DefaultHoldFor"/>.</param>
    /// <param name="maxHeldBodies">Most bodies held at once.</param>
    /// <param name="maxHeldBytes">Most bytes of body text held at once.</param>
    public ClaudeRequestBodyCorrelator(
        IRequestContentStore store,
        TimeProvider time,
        TimeSpan? holdFor = null,
        int maxHeldBodies = DefaultMaxHeldBodies,
        long maxHeldBytes = DefaultMaxHeldBytes)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxHeldBodies, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxHeldBytes, 0L);
        this.store = store;
        this.time = time;
        this.holdFor = holdFor ?? DefaultHoldFor;
        this.maxHeldBodies = maxHeldBodies;
        this.maxHeldBytes = maxHeldBytes;
    }

    /// <summary>The number of bodies currently held.</summary>
    public int HeldCount => held.Count;

    /// <summary>Holds newly received bodies, dropping the oldest when the bounds are exceeded.</summary>
    /// <param name="bodies">Bodies parsed from this flush's logs.</param>
    /// <param name="problems">Writer that records a warning for a body dropped without a call.</param>
    public void Hold(IReadOnlyList<CollectedClaudeRequestBodyCandidate> bodies, IRelationalStoreWriter problems)
    {
        ArgumentNullException.ThrowIfNull(bodies);
        ArgumentNullException.ThrowIfNull(problems);

        DateTimeOffset now = time.GetUtcNow();
        HashSet<string> heldLogIds = new(held.Select(static body => body.Candidate.LogId), StringComparer.Ordinal);
        foreach (CollectedClaudeRequestBodyCandidate body in bodies)
        {
            // A log id is derived from the log's content, so a held id is the same log exported again.
            if (!heldLogIds.Add(body.LogId))
            {
                continue;
            }

            held.Add(new HeldBody(body, ParseAt(body.Timestamp, now), now, SizeOf(body)));
            heldBytes += held[^1].Bytes;
        }

        while (held.Count > maxHeldBodies || heldBytes > maxHeldBytes)
        {
            Drop(held[0], EvictedSuffix, problems);
        }
    }

    /// <summary>
    /// Expires old bodies, then attaches every held body to the call it belongs to: a body moves when a
    /// better call appears, loses its content when a later body takes its call, and is attached again when
    /// its call was rewritten by this flush.
    /// </summary>
    /// <param name="problems">Writer that records a warning for a body dropped without a call.</param>
    /// <param name="rewrittenRecordIds">Records this flush wrote, whose attached content a rewrite may have removed.</param>
    public void Correlate(IRelationalStoreWriter problems, IReadOnlySet<string> rewrittenRecordIds)
    {
        ArgumentNullException.ThrowIfNull(problems);
        ArgumentNullException.ThrowIfNull(rewrittenRecordIds);

        DateTimeOffset now = time.GetUtcNow();
        foreach (HeldBody expired in held.Where(body => now - body.ReceivedAt >= holdFor).ToList())
        {
            Drop(expired, string.Create(CultureInfo.InvariantCulture, $" It was held for {holdFor.TotalMinutes:0.##} minutes and then dropped."), problems);
        }

        if (held.Count == 0)
        {
            return;
        }

        Dictionary<(string? Trace, string? Session, DateTimeOffset At), IReadOnlyList<StoredModelCallCandidate>> scopes = [];
        Dictionary<HeldBody, string> chosen = [];
        foreach (HeldBody body in held)
        {
            CollectedClaudeRequestBodyCandidate candidate = body.Candidate;
            if (string.IsNullOrWhiteSpace(candidate.TraceId) && string.IsNullOrWhiteSpace(candidate.SessionKey))
            {
                continue;
            }

            (string?, string?, DateTimeOffset) scope = (candidate.TraceId, candidate.SessionKey, body.At);
            if (!scopes.TryGetValue(scope, out IReadOnlyList<StoredModelCallCandidate>? calls))
            {
                calls = store.ModelCallCandidates(
                    candidate.TraceId,
                    candidate.SessionKey,
                    ClaudeRequestBodyMatcher.SearchFrom(body.At),
                    ClaudeRequestBodyMatcher.SearchTo(body.At));
                scopes[scope] = calls;
            }

            if (ClaudeRequestBodyMatcher.Select(candidate.SpanId, body.At, calls) is { } call)
            {
                chosen[body] = call.RecordId;
            }
        }

        Dictionary<string, HeldBody> winners = new(StringComparer.Ordinal);
        foreach ((HeldBody body, string callId) in chosen)
        {
            if (!winners.TryGetValue(callId, out HeldBody? current) || Outranks(body, current))
            {
                winners[callId] = body;
            }
        }

        Dictionary<HeldBody, string> targets = [];
        foreach (HeldBody body in held)
        {
            bool won = chosen.TryGetValue(body, out string? callId) && ReferenceEquals(winners[callId], body);
            body.Lost = chosen.ContainsKey(body) && !won;
            if (won)
            {
                targets[body] = callId!;
            }
        }

        // Clear first, so a call handed from one body to another ends with the new body's content.
        foreach (HeldBody body in held)
        {
            if (body.AttachedCallId is { } attached
                && !(targets.TryGetValue(body, out string? target) && string.Equals(target, attached, StringComparison.Ordinal))
                && !winners.ContainsKey(attached))
            {
                _ = store.ReplaceRequestContent(attached, [], []);
            }
        }

        foreach (HeldBody body in held)
        {
            if (!targets.TryGetValue(body, out string? target))
            {
                body.AttachedCallId = null;
                continue;
            }

            bool attachedHere = string.Equals(body.AttachedCallId, target, StringComparison.Ordinal);
            if (attachedHere && !rewrittenRecordIds.Contains(target))
            {
                continue;
            }

            body.AttachedCallId = store.ReplaceRequestContent(target, body.Parts(), body.Candidate.ToolDefinitions)
                ? target
                : null;
        }
    }

    private static bool Outranks(HeldBody challenger, HeldBody current)
    {
        int byTime = challenger.At.CompareTo(current.At);
        return byTime != 0
            ? byTime > 0
            : string.CompareOrdinal(challenger.Candidate.LogId, current.Candidate.LogId) > 0;
    }

    private void Drop(HeldBody body, string suffix, IRelationalStoreWriter problems)
    {
        _ = held.Remove(body);
        heldBytes -= body.Bytes;
        if (body.AttachedCallId is not null)
        {
            return;
        }

        CollectedClaudeRequestBodyCandidate candidate = body.Candidate;
        string reason = body.Lost ? LostReason : UnmatchedReason;
        problems.WriteProblem(new CollectedProblem(
            ProblemKey: string.Create(CultureInfo.InvariantCulture, $"otlp-log:{candidate.LogId}:{OtlpLogMapper.ClaudeRequestBodyUnusableCode}"),
            Severity: "warning",
            Code: OtlpLogMapper.ClaudeRequestBodyUnusableCode,
            Message: reason + suffix,
            SpanId: candidate.SpanId,
            Location: candidate.LogId,
            SessionKey: candidate.SessionKey,
            HarnessId: "claude-code",
            TimestampUtc: candidate.Timestamp,
            Stack: null));
    }

    private static DateTimeOffset ParseAt(string timestamp, DateTimeOffset fallback) =>
        DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)
            ? parsed.ToUniversalTime()
            : fallback;

    private static long SizeOf(CollectedClaudeRequestBodyCandidate body)
    {
        long characters = 0;
        foreach (ClaudeRequestBodyPart part in body.Parts)
        {
            characters += part.Text.Length;
        }

        return characters * 2;
    }

    private sealed class HeldBody(CollectedClaudeRequestBodyCandidate candidate, DateTimeOffset at, DateTimeOffset receivedAt, long bytes)
    {
        private IReadOnlyList<CollectedContentPart>? parts;

        public CollectedClaudeRequestBodyCandidate Candidate { get; } = candidate;

        public DateTimeOffset At { get; } = at;

        public DateTimeOffset ReceivedAt { get; } = receivedAt;

        public long Bytes { get; } = bytes;

        public string? AttachedCallId { get; set; }

        public bool Lost { get; set; }

        public IReadOnlyList<CollectedContentPart> Parts() => parts ??= OtlpLogMapper.MeasureRequestBodyParts(Candidate);
    }
}
