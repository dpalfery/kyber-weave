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
    public int DeleteTextWithoutSession(DateTimeOffset startedBefore)
    {
        // Read before the records, so a record written after them stops the deletion.
        long writeMarker = database.QueryRows(
            new StoredWriteMarker(),
            static reader => reader.GetInt64(reader.GetOrdinal("records_write_seq"))) is [var stored, ..] ? stored : 0L;
        IReadOnlyList<string> recordIds = database.QueryRows(new RecordsWithTextWithoutSession { StartedBefore = startedBefore }, ReadSpanId);
        return DeleteText(recordIds, new MarkTextWithoutSessionDeleted { SpanIds = recordIds, WriteMarker = writeMarker });
    }

    /// <summary>Deletes the text of records in one write, whose first statement marks them or refuses.</summary>
    private int DeleteText(IReadOnlyList<string> recordIds, IStoreStatement mark)
    {
        if (recordIds.Count == 0)
        {
            return 0;
        }

        IReadOnlyList<PartText> partTexts = database.QueryRows(new ContentPartTextsOfRecords { SpanIds = recordIds }, ReadPartText);
        int before = CountTexts(recordIds);
        List<IStoreStatement> batch = new((partTexts.Count * 3) + 3) { mark };
        foreach (PartText part in partTexts)
        {
            AppendPartDelete(batch, part);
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
