using System.Globalization;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;

namespace KyberDash.Data.Repositories;

/// <summary>
/// Reads one page of a session's requests, reconciliations or problems, and the prompt previews its requests
/// show. Each section is one paged read that returns only its page.
/// </summary>
internal sealed class SessionSectionReader : ISessionSectionReader
{
    private readonly IStoreDatabase database;

    /// <summary>Creates the reader.</summary>
    /// <param name="database">Database the reads run against.</param>
    public SessionSectionReader(IStoreDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        this.database = database;
    }

    /// <inheritdoc />
    public SessionRequestFigurePageResult SessionRequestFigures(string sessionKey, int page, int limit, string order = "desc")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        PageWindow window = new(page, limit);
        IStoreStatement requests = SectionSortOrder.IsAscending(order)
            ? new SessionRequestsAscending { SessionKey = sessionKey, Page = window }
            : new SessionRequestsDescending { SessionKey = sessionKey, Page = window };

        // The page statement carries the total in every row, so the page and its total come from one
        // evaluation of the request chain; only an empty page needs a second statement for the total.
        IReadOnlyList<(ReadTimeSessionRequestSummary Row, int PageTotal)> paged = database.QueryRows<(ReadTimeSessionRequestSummary Row, int PageTotal)>(
            requests,
            static reader =>
            {
                string? requestStartedRaw = SqlText.ReadNullableString(reader, "request_started_at_utc");
                DateTimeOffset? requestStarted = requestStartedRaw is null ? null : SqlText.ParseTimestampRequired(requestStartedRaw, "record.started_at_utc");
                string? requestModel = SqlText.ReadNullableString(reader, "request_model_id");
                string? firstTurnStartedRaw = SqlText.ReadNullableString(reader, "first_turn_started_at_utc");
                DateTimeOffset? firstTurnStarted = firstTurnStartedRaw is null ? null : SqlText.ParseTimestampRequired(firstTurnStartedRaw, "owned turn started_at_utc");
                string? firstTurnModel = SqlText.ReadNullableString(reader, "first_turn_model_id");
                string? model = string.IsNullOrEmpty(requestModel) ? firstTurnModel : requestModel;
                string timestampUtc = requestStarted.HasValue
                    ? StoredTimestamp.Format(requestStarted.Value)
                    : (firstTurnStarted.HasValue ? StoredTimestamp.Format(firstTurnStarted.Value) : string.Empty);
                return (new ReadTimeSessionRequestSummary(
                    RequestSpanId: reader.GetString(reader.GetOrdinal("request_span_id")),
                    TimestampUtc: timestampUtc,
                    Turns: reader.GetInt32(reader.GetOrdinal("turn_total")),
                    Model: model,
                    PromptPreview: null), reader.GetInt32(reader.GetOrdinal("page_total")));
            });

        ReadTimeSessionRequestSummary[] rows = [.. paged.Select(static entry => entry.Row)];
        int total = paged.Count > 0
            ? paged[0].PageTotal
            : ReadCount(new CountSessionRequests { SessionKey = sessionKey });

        return new SessionRequestFigurePageResult(rows, total);
    }

    /// <inheritdoc />
    public SessionReconciliationFigurePageResult SessionReconciliationFigures(string sessionKey, int page, int limit, string order = "desc")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        PageWindow window = new(page, limit);
        IStoreStatement reconciliations = SectionSortOrder.IsAscending(order)
            ? new SessionReconciliationsAscending { SessionKey = sessionKey, Page = window }
            : new SessionReconciliationsDescending { SessionKey = sessionKey, Page = window };

        IReadOnlyList<(ReadTimeTurnReconciliation Row, int PageTotal)> paged = database.QueryRows<(ReadTimeTurnReconciliation Row, int PageTotal)>(
            reconciliations,
            static reader => (new ReadTimeTurnReconciliation(
                RequestSpanId: reader.GetString(reader.GetOrdinal("span_id")),
                RootInput: SqlText.ReadNullableInt64(reader, "reported_input"),
                SumChatInput: reader.GetInt64(reader.GetOrdinal("sum_chat_input")),
                InputMatch: reader.GetInt64(reader.GetOrdinal("input_match")) == 1L,
                RootOutput: SqlText.ReadNullableInt64(reader, "reported_output"),
                SumChatOutput: reader.GetInt64(reader.GetOrdinal("sum_chat_output")),
                OutputMatch: reader.GetInt64(reader.GetOrdinal("output_match")) == 1L), reader.GetInt32(reader.GetOrdinal("page_total"))));

        // As for the request page: the total comes from the page statement's own rows.
        ReadTimeTurnReconciliation[] rows = [.. paged.Select(static entry => entry.Row)];
        int total = paged.Count == 0
            ? ReadCount(new CountSessionReconciliations { SessionKey = sessionKey })
            : paged[0].PageTotal;

        return new SessionReconciliationFigurePageResult(rows, total);
    }

    /// <inheritdoc />
    public SessionProblemPageResult SessionProblems(string sessionKey, int page, int limit, string order = "desc")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        PageWindow window = new(page, limit);
        IStoreStatement problems = SectionSortOrder.IsAscending(order)
            ? new SessionProblemsAscending { SessionKey = sessionKey, Page = window }
            : new SessionProblemsDescending { SessionKey = sessionKey, Page = window };

        IReadOnlyList<Problem> rows = database.QueryRows<Problem>(
            problems,
            static reader =>
            {
                string? location = SqlText.ReadNullableString(reader, "location") ?? SqlText.ReadNullableString(reader, "problem_span_id");
                return new Problem(
                    StoredVocabulary.ParseProblemSeverityValue(reader.GetString(reader.GetOrdinal("severity"))),
                    reader.GetString(reader.GetOrdinal("code")),
                    reader.GetString(reader.GetOrdinal("message")),
                    location,
                    SqlText.ReadNullableString(reader, "stack"));
            });

        return new SessionProblemPageResult(rows, ReadCount(new CountSessionProblems { SessionKey = sessionKey }));
    }

    /// <inheritdoc />
    public IReadOnlyList<StoredRequestPromptPreview> RequestPromptPreviews(string sessionKey, IReadOnlyCollection<string> requestSpanIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionKey);
        ArgumentNullException.ThrowIfNull(requestSpanIds);
        string[] requested = [.. requestSpanIds.Distinct(StringComparer.Ordinal)];
        if (requested.Length == 0)
        {
            return [];
        }

        List<(string Root, int Ord, string Span, int PartPosition, ContentBucket Bucket, string? PlainText)> partRows =
            [.. database.QueryRows<(string Root, int Ord, string Span, int PartPosition, ContentBucket Bucket, string? PlainText)>(
                new RequestPromptParts { SessionKey = sessionKey, RequestSpanIds = requested },
                static reader => (
                    reader.GetString(reader.GetOrdinal("root")),
                    reader.GetInt32(reader.GetOrdinal("ord")),
                    reader.GetString(reader.GetOrdinal("span_id")),
                    reader.GetInt32(reader.GetOrdinal("position")),
                    StoredVocabulary.ParseContentBucket(reader.GetString(reader.GetOrdinal("bucket"))),
                    SqlText.ReadNullableString(reader, "part_text")))];

        List<StoredRequestPromptPreview> previews = new(requested.Length);
        foreach (string root in requested)
        {
            previews.Add(new StoredRequestPromptPreview(root, ExtractRequestPreviewFromRows(root, partRows)));
        }

        return previews;
    }

    /// <summary>
    /// Resolves one request root's preview from the ordered part rows its subtree's candidates
    /// produced: the request's own prompt-bucket parts first, then its owned turns' in turn order,
    /// with the first candidate carrying a prompt-bucket part deciding — the same rule the detail
    /// figures' preview extraction applies. The rows carry only the two fields that rule reads,
    /// so no content part is materialized.
    /// </summary>
    /// <param name="root">Request span the preview answers.</param>
    /// <param name="partRows">The read's ordered part rows across every requested root.</param>
    /// <returns>The truncated preview, or <see langword="null"/> when no candidate carries one.</returns>
    private static string? ExtractRequestPreviewFromRows(
        string root,
        List<(string Root, int Ord, string Span, int PartPosition, ContentBucket Bucket, string? PlainText)> partRows)
    {
        foreach (IGrouping<(int Ord, string Span), (string Root, int Ord, string Span, int PartPosition, ContentBucket Bucket, string? PlainText)> group in partRows
            .Where(row => string.Equals(row.Root, root, StringComparison.Ordinal))
            .GroupBy(static row => (row.Ord, row.Span))
            .OrderBy(static group => group.Key.Ord))
        {
            if (group.Any(static row => SessionFigureMath.IsPromptBucket(row.Bucket)))
            {
                return SessionFigureMath.ExtractPrompt(
                    [.. group.OrderBy(static row => row.PartPosition).Select(static row => (row.Bucket, row.PlainText))]);
            }
        }

        return null;
    }

    /// <summary>Reads the total of a section.</summary>
    /// <param name="count">Statement that counts the section's rows.</param>
    /// <returns>The row count.</returns>
    private int ReadCount(IStoreStatement count)
    {
        IReadOnlyList<int> rows = database.QueryRows<int>(count, static reader => reader.GetInt32(reader.GetOrdinal("page_total")));
        return rows.Count == 1
            ? rows[0]
            : throw new StoredDataException($"Expected 1 count row from {count.GetType().Name}, got {rows.Count.ToString(CultureInfo.InvariantCulture)}.");
    }
}
