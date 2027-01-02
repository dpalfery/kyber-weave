using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>SQL shared by the reads of model turns that came without a context size.</summary>
internal static class ModelUsageSql
{
    /// <summary>Keeps the turns that used tokens and have neither a reported nor a declared context size.</summary>
    internal const string IsUnsizedTurn = """
        r.op = 'llm.invoke'
        AND NOT EXISTS (SELECT 1 FROM record_reported_context_window rcw WHERE rcw.span_id = r.span_id)
        AND NOT EXISTS (SELECT 1 FROM record_declared_context_window rdcw WHERE rdcw.span_id = r.span_id)
        AND (EXISTS (SELECT 1 FROM record_token_count rtc WHERE rtc.span_id = r.span_id AND rtc.token_count > 0)
        OR EXISTS (SELECT 1 FROM record_reported_total rrt WHERE rrt.span_id = r.span_id AND rrt.token_count > 0))
        """;
}

/// <summary>Reads each tool and model with a turn that came without a context size, also a turn of no session.</summary>
[StoreSql($"""
    SELECT DISTINCT r.harness_id, rm.model_id
    FROM record r
    JOIN record_model rm ON rm.span_id = r.span_id
    WHERE {ModelUsageSql.IsUnsizedTurn}
    ORDER BY r.harness_id, rm.model_id;
    """)]
internal sealed record UnsizedModels : IStoreStatement;

/// <summary>Reads each session in which one of some models had a turn that came without a context size.</summary>
[StoreSql($"""
    SELECT DISTINCT r.harness_id, rm.model_id, rsl.session_key
    FROM record r
    JOIN record_model rm ON rm.span_id = r.span_id
    JOIN record_session_link rsl ON rsl.span_id = r.span_id
    WHERE {ModelUsageSql.IsUnsizedTurn}
    AND rm.model_id IN (SELECT value FROM json_each($models))
    ORDER BY r.harness_id, rm.model_id, rsl.session_key;
    """)]
internal sealed record UnsizedModelUses : IStoreStatement
{
    /// <summary>Model names to look for.</summary>
    public required IReadOnlyCollection<string> Models { get; init => field = StoreValue.Keys(value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) =>
        parameters.Add("$models", SqliteType.Text).Value = StoreValue.JsonArray(Models);
}
