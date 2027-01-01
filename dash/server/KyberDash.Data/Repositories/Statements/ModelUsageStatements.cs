using KyberDash.Core.Repositories;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Reads each tool, model and session with a turn that used tokens and has neither a reported nor a declared context size.</summary>
[StoreSql("""
    SELECT DISTINCT r.harness_id, rm.model_id, rsl.session_key
    FROM record r
    JOIN record_model rm ON rm.span_id = r.span_id
    JOIN record_session_link rsl ON rsl.span_id = r.span_id
    LEFT JOIN record_reported_context_window rcw ON rcw.span_id = r.span_id
    LEFT JOIN record_declared_context_window rdcw ON rdcw.span_id = r.span_id
    WHERE r.op = 'llm.invoke' AND rcw.span_id IS NULL AND rdcw.span_id IS NULL
    AND EXISTS (SELECT 1 FROM record_token_count rtc WHERE rtc.span_id = r.span_id AND rtc.token_count > 0)
    ORDER BY r.harness_id, rm.model_id, rsl.session_key;
    """)]
internal sealed record UnsizedModelUses : IStoreStatement;
