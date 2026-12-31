using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>
/// Picks the statement that reads one kind of record detail: the scoped one, or without a scope the one that
/// reads the whole store.
/// </summary>
internal static class RecordStatements
{
    /// <summary>Reads the scalar columns of the records.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement Headers(RecordScope? scope) =>
        scope is null ? new AllRecordHeaders() : new RecordHeaders { Scope = scope };

    /// <summary>Reads the token counts.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement TokenCounts(RecordScope? scope) =>
        scope is null ? new AllRecordTokenCounts() : new RecordTokenCounts { Scope = scope };

    /// <summary>Reads the reported token totals.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement ReportedTotals(RecordScope? scope) =>
        scope is null ? new AllRecordReportedTotals() : new RecordReportedTotals { Scope = scope };

    /// <summary>Reads the reported costs.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement ReportedCosts(RecordScope? scope) =>
        scope is null ? new AllRecordReportedCosts() : new RecordReportedCosts { Scope = scope };

    /// <summary>Reads the error, correction and context window signals.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement Signals(RecordScope? scope) =>
        scope is null ? new AllRecordSignalRows() : new RecordSignalRows { Scope = scope };

    /// <summary>Reads the skills invoked.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement SkillInvocations(RecordScope? scope) =>
        scope is null ? new AllRecordSkillInvocations() : new RecordSkillInvocations { Scope = scope };

    /// <summary>Reads the skills listed.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement SkillListings(RecordScope? scope) =>
        scope is null ? new AllRecordSkillListings() : new RecordSkillListings { Scope = scope };

    /// <summary>Reads the content parts.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement ContentParts(RecordScope? scope) =>
        scope is null ? new AllRecordContentParts() : new RecordContentParts { Scope = scope, Bucket = null };

    /// <summary>Reads the tool definitions.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement ToolDefinitions(RecordScope? scope) =>
        scope is null ? new AllRecordToolDefinitions() : new RecordToolDefinitions { Scope = scope };

    /// <summary>Reads the tool calls.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement ToolCalls(RecordScope? scope) =>
        scope is null ? new AllRecordToolCalls() : new RecordToolCalls { Scope = scope };

    /// <summary>Reads the agent invocations.</summary>
    /// <param name="scope">Records to read, or <see langword="null"/> for all.</param>
    /// <returns>The statement.</returns>
    internal static IStoreStatement AgentInvocations(RecordScope? scope) =>
        scope is null ? new AllRecordAgentInvocations() : new RecordAgentInvocations { Scope = scope };
}

/// <summary>Reads the scalar columns of the records in scope.</summary>
[StoreSql($"""
    SELECT {RecordColumnSql.HeaderColumns}
    {RecordColumnSql.HeaderFrom}
    WHERE r.span_id IN ({RecordScope.SpanIds})
    ORDER BY r.rowid ASC
    """)]
internal sealed record RecordHeaders : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the scalar columns of the records in the store.</summary>
[StoreSql($"""
    SELECT {RecordColumnSql.HeaderColumns}
    {RecordColumnSql.HeaderFrom}
    ORDER BY r.rowid ASC
    """)]
internal sealed record AllRecordHeaders : IStoreStatement;

/// <summary>Reads the token counts in scope.</summary>
[StoreSql($"""
    SELECT rtc.span_id, rtc.token_class, rtc.token_count FROM record_token_count rtc
    WHERE rtc.span_id IN ({RecordScope.SpanIds})
    ORDER BY rtc.rowid ASC
    """)]
internal sealed record RecordTokenCounts : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the token counts in the store.</summary>
[StoreSql("""
    SELECT rtc.span_id, rtc.token_class, rtc.token_count FROM record_token_count rtc
    ORDER BY rtc.rowid ASC
    """)]
internal sealed record AllRecordTokenCounts : IStoreStatement;

/// <summary>Reads the reported token totals in scope.</summary>
[StoreSql($"""
    SELECT rrt.span_id, rrt.direction, rrt.token_count FROM record_reported_total rrt
    WHERE rrt.span_id IN ({RecordScope.SpanIds})
    ORDER BY rrt.rowid ASC
    """)]
internal sealed record RecordReportedTotals : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the reported token totals in the store.</summary>
[StoreSql("""
    SELECT rrt.span_id, rrt.direction, rrt.token_count FROM record_reported_total rrt
    ORDER BY rrt.rowid ASC
    """)]
internal sealed record AllRecordReportedTotals : IStoreStatement;

/// <summary>Reads the reported costs in scope.</summary>
[StoreSql($"""
    SELECT rrc.span_id, rrc.amount, rrc.currency FROM record_reported_cost rrc
    WHERE rrc.span_id IN ({RecordScope.SpanIds})
    ORDER BY rrc.rowid ASC
    """)]
internal sealed record RecordReportedCosts : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the reported costs in the store.</summary>
[StoreSql("""
    SELECT rrc.span_id, rrc.amount, rrc.currency FROM record_reported_cost rrc
    ORDER BY rrc.rowid ASC
    """)]
internal sealed record AllRecordReportedCosts : IStoreStatement;

/// <summary>Reads the error, correction and context window signals in scope.</summary>
[StoreSql($"""
    {RecordColumnSql.SignalRows}
    WHERE sig.span_id IN ({RecordScope.SpanIds})
    ORDER BY sig.span_id ASC
    """)]
internal sealed record RecordSignalRows : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the error, correction and context window signals in the store.</summary>
[StoreSql($"""
    {RecordColumnSql.SignalRows}
    ORDER BY sig.span_id ASC
    """)]
internal sealed record AllRecordSignalRows : IStoreStatement;

/// <summary>Reads the skills invoked in scope.</summary>
[StoreSql($"""
    SELECT rsi.span_id, rsi.skill_name FROM record_skill_invocation rsi
    WHERE rsi.span_id IN ({RecordScope.SpanIds})
    ORDER BY rsi.rowid ASC
    """)]
internal sealed record RecordSkillInvocations : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the skills invoked in the store.</summary>
[StoreSql("""
    SELECT rsi.span_id, rsi.skill_name FROM record_skill_invocation rsi
    ORDER BY rsi.rowid ASC
    """)]
internal sealed record AllRecordSkillInvocations : IStoreStatement;

/// <summary>Reads the skills listed in scope.</summary>
[StoreSql($"""
    SELECT rsk.span_id, rsk.skill_name FROM record_skill_listing rsk
    WHERE rsk.span_id IN ({RecordScope.SpanIds})
    ORDER BY rsk.span_id ASC, rsk.position ASC
    """)]
internal sealed record RecordSkillListings : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the skills listed in the store.</summary>
[StoreSql("""
    SELECT rsk.span_id, rsk.skill_name FROM record_skill_listing rsk
    ORDER BY rsk.span_id ASC, rsk.position ASC
    """)]
internal sealed record AllRecordSkillListings : IStoreStatement;

/// <summary>Reads the content parts in the store.</summary>
[StoreSql($"""
    SELECT cp.span_id, {RecordColumnSql.ContentPartColumns}
    {RecordColumnSql.ContentPartFrom}
    ORDER BY cp.span_id ASC, cp.position ASC
    """)]
internal sealed record AllRecordContentParts : IStoreStatement;

/// <summary>Reads the tool definitions in scope.</summary>
[StoreSql($"""
    {RecordColumnSql.ToolDefinitionRows}
    WHERE td.span_id IN ({RecordScope.SpanIds})
    ORDER BY td.span_id ASC, td.position ASC
    """)]
internal sealed record RecordToolDefinitions : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the tool definitions in the store.</summary>
[StoreSql($"""
    {RecordColumnSql.ToolDefinitionRows}
    ORDER BY td.span_id ASC, td.position ASC
    """)]
internal sealed record AllRecordToolDefinitions : IStoreStatement;

/// <summary>Reads the tool calls in scope.</summary>
[StoreSql($"""
    SELECT tc.span_id, {RecordColumnSql.ToolCallColumns}
    {RecordColumnSql.ToolCallFrom}
    WHERE tc.span_id IN ({RecordScope.SpanIds})
    ORDER BY tc.rowid ASC
    """)]
internal sealed record RecordToolCalls : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the tool calls in the store.</summary>
[StoreSql($"""
    SELECT tc.span_id, {RecordColumnSql.ToolCallColumns}
    {RecordColumnSql.ToolCallFrom}
    ORDER BY tc.rowid ASC
    """)]
internal sealed record AllRecordToolCalls : IStoreStatement;

/// <summary>Reads the agent invocations in scope.</summary>
[StoreSql($"""
    {RecordColumnSql.AgentInvocationRows}
    WHERE ai.span_id IN ({RecordScope.SpanIds})
    ORDER BY ai.rowid ASC
    """)]
internal sealed record RecordAgentInvocations : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the agent invocations in the store.</summary>
[StoreSql($"""
    {RecordColumnSql.AgentInvocationRows}
    ORDER BY ai.rowid ASC
    """)]
internal sealed record AllRecordAgentInvocations : IStoreStatement;

/// <summary>Reads the tool calls in scope without their input or result text.</summary>
[StoreSql($"""
    SELECT tc.span_id, {RecordColumnSql.ToolCallMetadataColumns}
    {RecordColumnSql.ToolCallMetadataFrom}
    WHERE tc.span_id IN ({RecordScope.SpanIds})
    ORDER BY tc.rowid ASC
    """)]
internal sealed record RecordToolCallMetadata : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the record columns a session list figure uses.</summary>
[StoreSql($"""
    SELECT {RecordColumnSql.FigureColumns}
    FROM record r
    {RecordColumnSql.FigureJoins}
    WHERE r.span_id IN ({RecordScope.SpanIds})
    ORDER BY r.rowid ASC
    """)]
internal sealed record ListFigureRecords : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the record columns a report figure uses: those of a list figure and the source.</summary>
[StoreSql($"""
    SELECT {RecordColumnSql.FigureColumns}, src.source_kind, src.harness_id AS source_harness_id, src.locator
    FROM record r
    JOIN source src ON src.source_id = r.source_id
    {RecordColumnSql.FigureJoins}
    WHERE r.span_id IN ({RecordScope.SpanIds})
    ORDER BY r.rowid ASC
    """)]
internal sealed record ReportFigureRecords : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the names of the tools offered to the records in scope.</summary>
[StoreSql($"""
    SELECT td.span_id, td.position, td.tool_name FROM tool_definition td
    WHERE td.span_id IN ({RecordScope.SpanIds})
    ORDER BY td.span_id ASC, td.position ASC
    """)]
internal sealed record OfferedToolNames : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}

/// <summary>Reads the names of the tools the records in scope called.</summary>
[StoreSql($"""
    SELECT tc.span_id, tc.call_id, tc.tool_name FROM tool_call tc
    WHERE tc.span_id IN ({RecordScope.SpanIds})
    """)]
internal sealed record CalledToolNames : IStoreStatement
{
    /// <summary>Records to read.</summary>
    public required RecordScope Scope { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters) => Scope.Bind(parameters);
}
