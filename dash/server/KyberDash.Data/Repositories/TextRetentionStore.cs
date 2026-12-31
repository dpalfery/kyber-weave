using System.Text;
using KyberDash.Contracts.Repositories;
using KyberDash.Core.Repositories;
using KyberDash.Data.Repositories.Statements;
using KyberDash.Domain;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories;

/// <summary>Deletes captured text and keeps its size.</summary>
internal sealed class TextRetentionStore : ITextRetentionStore
{
    /// <summary>Records whose text is read at a time, so a long session is never held in memory whole.</summary>
    private const int RecordsPerRead = 100;

    private readonly IStoreDatabase database;
    private readonly IStoreTransactions transactions;
    private readonly ITextTokenizer tokenizer;

    /// <summary>Creates the store.</summary>
    /// <param name="database">Runs the reads.</param>
    /// <param name="transactions">Runs the writes.</param>
    /// <param name="tokenizer">Counts each text before it is deleted, so the context view keeps the figure it counted from the text until then.</param>
    public TextRetentionStore(IStoreDatabase database, IStoreTransactions transactions, ITextTokenizer tokenizer)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(transactions);
        ArgumentNullException.ThrowIfNull(tokenizer);
        this.database = database;
        this.transactions = transactions;
        this.tokenizer = tokenizer;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> SessionsWithTextIdleSince(DateTimeOffset idleSince) =>
        database.QueryRows(
            new SessionsWithTextIdleSince { IdleSince = idleSince },
            static reader => reader.GetString(reader.GetOrdinal("session_key")));

    /// <inheritdoc />
    public int DeleteSessionText(string sessionKey, DateTimeOffset idleSince, long writeMarker) =>
        DeleteText(
            database.QueryRows(new RecordIdsOfSession { SessionKey = sessionKey }, ReadSpanId),
            new MarkSessionTextDeleted { SessionKey = sessionKey, IdleSince = idleSince, WriteMarker = writeMarker });

    /// <inheritdoc />
    public IReadOnlyList<string> RecordsWithTextOutsideSessions(DateTimeOffset startedBefore) =>
        database.QueryRows(new RecordsWithTextOutsideSessions { StartedBefore = startedBefore }, ReadSpanId);

    /// <inheritdoc />
    public int DeleteTextOutsideSessions(IReadOnlyList<string> recordIds, DateTimeOffset startedBefore, long writeMarker) =>
        DeleteText(
            recordIds,
            new MarkTextOutsideSessionsDeleted { SpanIds = recordIds, StartedBefore = startedBefore, WriteMarker = writeMarker });

    /// <inheritdoc />
    public bool RecordTextDeleted(int days, string cutoffUtc, long writeMarker)
    {
        ArgumentNullException.ThrowIfNull(cutoffUtc);
        return transactions.Execute(
        [
            new RecordTextDeletedThrough { CutoffUtc = cutoffUtc, Days = days, WriteMarker = writeMarker },
            new RecordTextDeletionDays { Days = days, WriteMarker = writeMarker },
        ]) > 0;
    }

    /// <summary>Deletes the text of records in one write, whose first statement marks them or refuses.</summary>
    /// <remarks>
    /// The texts are measured before the write and a group of records at a time, so the write holds only sizes. A
    /// text that changes meanwhile moves the write marker, and then the first statement refuses.
    /// </remarks>
    private int DeleteText(IReadOnlyList<string> recordIds, IStoreStatement mark)
    {
        ArgumentNullException.ThrowIfNull(recordIds);
        if (recordIds.Count == 0)
        {
            return 0;
        }

        int before = CountTexts(recordIds);
        List<IStoreStatement> batch = [mark];
        foreach (string[] group in recordIds.Chunk(RecordsPerRead))
        {
            foreach (PartText part in database.QueryRows(new ContentPartTextsOfRecords { SpanIds = group }, ReadPartText))
            {
                AppendPartDelete(batch, part);
            }
        }

        batch.Add(new DeleteToolInputTexts { SpanIds = recordIds });
        batch.Add(new DeleteToolResultTexts { SpanIds = recordIds });
        transactions.Execute(batch);
        return before - CountTexts(recordIds);
    }

    private int CountTexts(IReadOnlyList<string> recordIds) =>
        database.QueryRows(new CountTextsOfRecords { SpanIds = recordIds }, static reader => reader.GetInt32(reader.GetOrdinal("texts")))[0];

    private static string ReadSpanId(SqliteDataReader reader) => reader.GetString(reader.GetOrdinal("span_id"));

    private void AppendPartDelete(List<IStoreStatement> batch, PartText part)
    {
        TokenCount measured = tokenizer.Count(part.Text, part.Model);
        batch.Add(new KeepContentPartSize
        {
            SpanId = part.SpanId,
            Position = part.Position,
            Utf8Bytes = part.OriginalUtf8Bytes ?? Encoding.UTF8.GetByteCount(part.Text),
            Characters = part.Text.Length,
            MeasuredTokens = measured.Count,
        });
        batch.Add(new KeepContentPartTokenizer
        {
            SpanId = part.SpanId,
            Position = part.Position,
            Tokenizer = measured.Tokenizer,
            IsModelOwn = measured.IsModelOwn,
        });
        batch.Add(new DeleteContentPartText { SpanId = part.SpanId, Position = part.Position });
    }

    private static PartText ReadPartText(SqliteDataReader reader) => new(
        reader.GetString(reader.GetOrdinal("span_id")),
        reader.GetInt32(reader.GetOrdinal("position")),
        reader.GetString(reader.GetOrdinal("part_text")),
        SqlText.ReadNullableString(reader, "model_id"),
        SqlText.ReadNullableInt64(reader, "original_utf8_bytes"));

    /// <summary>One stored content part text.</summary>
    /// <param name="SpanId">Record that holds it.</param>
    /// <param name="Position">Position of the part on the record.</param>
    /// <param name="Text">The text.</param>
    /// <param name="Model">Model the record was sent to, or <see langword="null"/> when unknown.</param>
    /// <param name="OriginalUtf8Bytes">Size before the text was cut at capture, or <see langword="null"/> when it was not cut.</param>
    private sealed record PartText(string SpanId, int Position, string Text, string? Model, long? OriginalUtf8Bytes);
}
