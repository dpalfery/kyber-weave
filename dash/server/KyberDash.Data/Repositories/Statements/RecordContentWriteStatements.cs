using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Stores one part of a record's content.</summary>
[StoreSql("INSERT INTO content_part (span_id, position, bucket) VALUES ($spanId, $position, $bucket);")]
internal sealed record InsertContentPart : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>What the part is.</summary>
    public required ContentBucket Bucket { get; init => field = StoreValue.InSet(value, StoredVocabulary.FormatContentBucket); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$bucket", SqliteType.Text).Value = StoredVocabulary.FormatContentBucket(Bucket);
    }
}

/// <summary>Stores the text of a content part.</summary>
[StoreSql("INSERT INTO content_part_text (span_id, position, part_text) VALUES ($spanId, $position, $partText);")]
internal sealed record InsertContentPartText : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_text", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>The text.</summary>
    public required string PartText { get; init => field = StoreValue.Text("content_part_text", "part_text", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$partText", SqliteType.Text).Value = PartText;
    }
}

/// <summary>Stores the size of a content part whose text is not kept.</summary>
[StoreSql("""
    INSERT INTO content_part_withheld (span_id, position, utf8_bytes, characters, measured_tokens)
    VALUES ($spanId, $position, $utf8Bytes, $characters, $measuredTokens);
    """)]
internal sealed record InsertContentPartWithheld : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_withheld", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Size in bytes.</summary>
    public required long Utf8Bytes { get; init; }

    /// <summary>Size in characters.</summary>
    public required long Characters { get; init; }

    /// <summary>Size in tokens.</summary>
    public required long MeasuredTokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$utf8Bytes", SqliteType.Integer).Value = Utf8Bytes;
        parameters.Add("$characters", SqliteType.Integer).Value = Characters;
        parameters.Add("$measuredTokens", SqliteType.Integer).Value = MeasuredTokens;
    }
}

/// <summary>Stores the tokenizer that measured a content part whose text is not kept.</summary>
[StoreSql("INSERT INTO content_part_withheld_tokenizer (span_id, position, tokenizer, is_model_own) VALUES ($spanId, $position, $tokenizer, $isModelOwn);")]
internal sealed record InsertContentPartWithheldTokenizer : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_withheld_tokenizer", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the tokenizer.</summary>
    public required string Tokenizer { get; init => field = StoreValue.Text("content_part_withheld_tokenizer", "tokenizer", value); }

    /// <summary>Whether it is the model's own tokenizer.</summary>
    public required bool IsModelOwn { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$tokenizer", SqliteType.Text).Value = Tokenizer;
        parameters.Add("$isModelOwn", SqliteType.Integer).Value = IsModelOwn;
    }
}

/// <summary>Stores the tokens a harness reported for a content part.</summary>
[StoreSql("INSERT INTO content_part_reported_tokens (span_id, position, token_count) VALUES ($spanId, $position, $tokenCount);")]
internal sealed record InsertContentPartReportedTokens : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_reported_tokens", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>The count.</summary>
    public required long TokenCount { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$tokenCount", SqliteType.Integer).Value = TokenCount;
    }
}

/// <summary>Stores the server a content part came from.</summary>
[StoreSql("INSERT INTO content_part_server (span_id, position, server_name) VALUES ($spanId, $position, $serverName);")]
internal sealed record InsertContentPartServer : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_server", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the server.</summary>
    public required string ServerName { get; init => field = StoreValue.Text("content_part_server", "server_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$serverName", SqliteType.Text).Value = ServerName;
    }
}

/// <summary>Stores the role a content part was sent with.</summary>
[StoreSql("INSERT INTO content_part_role (span_id, position, role_name) VALUES ($spanId, $position, $roleName);")]
internal sealed record InsertContentPartRole : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_role", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the role.</summary>
    public required string RoleName { get; init => field = StoreValue.Text("content_part_role", "role_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$roleName", SqliteType.Text).Value = RoleName;
    }
}

/// <summary>Stores whether a content part stayed in the context.</summary>
[StoreSql("INSERT INTO content_part_residency (span_id, position, is_resident) VALUES ($spanId, $position, $isResident);")]
internal sealed record InsertContentPartResidency : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_residency", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Whether it stayed.</summary>
    public required bool IsResident { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$isResident", SqliteType.Integer).Value = IsResident;
    }
}

/// <summary>Stores the size of a content part before it was cut.</summary>
[StoreSql("INSERT INTO content_part_truncation (span_id, position, original_utf8_bytes) VALUES ($spanId, $position, $originalUtf8Bytes);")]
internal sealed record InsertContentPartTruncation : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("content_part_truncation", "span_id", value); }

    /// <summary>Position of the part on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Size in bytes before the cut.</summary>
    public required long OriginalUtf8Bytes { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$originalUtf8Bytes", SqliteType.Integer).Value = OriginalUtf8Bytes;
    }
}

/// <summary>Stores one tool a record offered the model.</summary>
[StoreSql("INSERT INTO tool_definition (span_id, position, tool_name, schema_tokens) VALUES ($spanId, $position, $toolName, $schemaTokens);")]
internal sealed record InsertToolDefinition : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_definition", "span_id", value); }

    /// <summary>Position of the definition on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the tool.</summary>
    public required string ToolName { get; init => field = StoreValue.Text("tool_definition", "tool_name", value); }

    /// <summary>Size of its schema in tokens.</summary>
    public required long SchemaTokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$toolName", SqliteType.Text).Value = ToolName;
        parameters.Add("$schemaTokens", SqliteType.Integer).Value = SchemaTokens;
    }
}

/// <summary>Stores the tokenizer that measured a tool definition.</summary>
[StoreSql("INSERT INTO tool_definition_tokenizer (span_id, position, tokenizer, is_model_own) VALUES ($spanId, $position, $tokenizer, $isModelOwn);")]
internal sealed record InsertToolDefinitionTokenizer : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_definition_tokenizer", "span_id", value); }

    /// <summary>Position of the definition on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the tokenizer.</summary>
    public required string Tokenizer { get; init => field = StoreValue.Text("tool_definition_tokenizer", "tokenizer", value); }

    /// <summary>Whether it is the model's own tokenizer.</summary>
    public required bool IsModelOwn { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$tokenizer", SqliteType.Text).Value = Tokenizer;
        parameters.Add("$isModelOwn", SqliteType.Integer).Value = IsModelOwn;
    }
}

/// <summary>Stores the server a tool definition came from.</summary>
[StoreSql("INSERT INTO tool_definition_server (span_id, position, server_name) VALUES ($spanId, $position, $serverName);")]
internal sealed record InsertToolDefinitionServer : IStoreStatement
{
    /// <summary>Span of the record.</summary>
    public required string SpanId { get; init => field = StoreValue.Text("tool_definition_server", "span_id", value); }

    /// <summary>Position of the definition on the record.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the server.</summary>
    public required string ServerName { get; init => field = StoreValue.Text("tool_definition_server", "server_name", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$spanId", SqliteType.Text).Value = SpanId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$serverName", SqliteType.Text).Value = ServerName;
    }
}
