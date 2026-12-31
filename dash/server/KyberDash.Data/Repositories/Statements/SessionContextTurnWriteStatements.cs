using KyberDash.Core.Repositories;
using Microsoft.Data.Sqlite;

namespace KyberDash.Data.Repositories.Statements;

/// <summary>Stores the context figures of one turn.</summary>
[StoreSql("""
    INSERT INTO session_context_turn (session_id, position, input_tokens, bucketed_tokens, residual_tokens, residual_attribution, builtin_tool_definition_tokens, fresh_input)
    VALUES ($sessionId, $position, $inputTokens, $bucketedTokens, $residualTokens, $residualAttribution, $builtinToolDefinitionTokens, $freshInput);
    """)]
internal sealed record InsertSessionContextTurn : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_turn", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>Input tokens.</summary>
    public required long InputTokens { get; init; }

    /// <summary>Tokens a part explains.</summary>
    public required long BucketedTokens { get; init; }

    /// <summary>Tokens no part explains.</summary>
    public required long ResidualTokens { get; init; }

    /// <summary>What the unexplained tokens are put down to.</summary>
    public required string ResidualAttribution { get; init => field = StoreValue.Text("session_context_turn", "residual_attribution", value); }

    /// <summary>Tokens of the built-in tool definitions.</summary>
    public required long BuiltinToolDefinitionTokens { get; init; }

    /// <summary>Input tokens not read from the cache.</summary>
    public required long FreshInput { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$inputTokens", SqliteType.Integer).Value = InputTokens;
        parameters.Add("$bucketedTokens", SqliteType.Integer).Value = BucketedTokens;
        parameters.Add("$residualTokens", SqliteType.Integer).Value = ResidualTokens;
        parameters.Add("$residualAttribution", SqliteType.Text).Value = ResidualAttribution;
        parameters.Add("$builtinToolDefinitionTokens", SqliteType.Integer).Value = BuiltinToolDefinitionTokens;
        parameters.Add("$freshInput", SqliteType.Integer).Value = FreshInput;
    }
}

/// <summary>Stores how full the context was at one turn.</summary>
[StoreSql("INSERT INTO session_context_turn_headroom (session_id, position, headroom, pressure) VALUES ($sessionId, $position, $headroom, $pressure);")]
internal sealed record InsertSessionContextTurnHeadroom : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_turn_headroom", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>Tokens left.</summary>
    public required long Headroom { get; init; }

    /// <summary>Share of the window in use.</summary>
    public required double Pressure { get; init => field = StoreValue.Finite("session_context_turn_headroom", "pressure", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$headroom", SqliteType.Integer).Value = Headroom;
        parameters.Add("$pressure", SqliteType.Real).Value = Pressure;
    }
}

/// <summary>Stores how fast the context grew at one turn.</summary>
[StoreSql("INSERT INTO session_context_turn_accumulation (session_id, position, rate) VALUES ($sessionId, $position, $rate);")]
internal sealed record InsertSessionContextTurnAccumulation : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_turn_accumulation", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>Tokens added per turn.</summary>
    public required double Rate { get; init => field = StoreValue.Finite("session_context_turn_accumulation", "rate", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$rate", SqliteType.Real).Value = Rate;
    }
}

/// <summary>Stores the tokens of one kind of content at one turn.</summary>
[StoreSql("INSERT INTO session_context_turn_bucket (session_id, position, bucket, tokens) VALUES ($sessionId, $position, $bucket, $tokens);")]
internal sealed record InsertSessionContextTurnBucket : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_turn_bucket", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>The kind of content.</summary>
    public required string Bucket { get; init => field = StoreValue.Text("session_context_turn_bucket", "bucket", value); }

    /// <summary>The tokens.</summary>
    public required long Tokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$bucket", SqliteType.Text).Value = Bucket;
        parameters.Add("$tokens", SqliteType.Integer).Value = Tokens;
    }
}

/// <summary>Stores the tokens of one server's tool definitions at one turn.</summary>
[StoreSql("INSERT INTO session_context_turn_server_definitions (session_id, position, server, tokens) VALUES ($sessionId, $position, $server, $tokens);")]
internal sealed record InsertSessionContextTurnServerDefinitions : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_turn_server_definitions", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the server.</summary>
    public required string Server { get; init => field = StoreValue.Text("session_context_turn_server_definitions", "server", value); }

    /// <summary>The tokens.</summary>
    public required long Tokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$server", SqliteType.Text).Value = Server;
        parameters.Add("$tokens", SqliteType.Integer).Value = Tokens;
    }
}

/// <summary>Stores one tokenizer that measured a turn.</summary>
[StoreSql("INSERT INTO session_context_turn_tokenizer (session_id, position, tokenizer, is_model_own) VALUES ($sessionId, $position, $tokenizer, $isModelOwn);")]
internal sealed record InsertSessionContextTurnTokenizer : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_turn_tokenizer", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>Name of the tokenizer.</summary>
    public required string Tokenizer { get; init => field = StoreValue.Text("session_context_turn_tokenizer", "tokenizer", value); }

    /// <summary>Whether it is the model's own tokenizer.</summary>
    public required bool IsModelOwn { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$tokenizer", SqliteType.Text).Value = Tokenizer;
        parameters.Add("$isModelOwn", SqliteType.Integer).Value = IsModelOwn;
    }
}

/// <summary>Stores the instructions removed at one turn.</summary>
[StoreSql("""
    INSERT INTO session_context_turn_stripped_instructions (session_id, position, block_count, tokens)
    VALUES ($sessionId, $position, $blockCount, $tokens);
    """)]
internal sealed record InsertSessionContextTurnStrippedInstructions : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_turn_stripped_instructions", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>Number of blocks removed.</summary>
    public required long BlockCount { get; init; }

    /// <summary>Tokens removed.</summary>
    public required long Tokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$blockCount", SqliteType.Integer).Value = BlockCount;
        parameters.Add("$tokens", SqliteType.Integer).Value = Tokens;
    }
}

/// <summary>Stores a jump in fresh input at one turn.</summary>
[StoreSql("""
    INSERT INTO session_context_turn_fresh_jump (session_id, position, previous_fresh_input, factor)
    VALUES ($sessionId, $position, $previousFreshInput, $factor);
    """)]
internal sealed record InsertSessionContextTurnFreshJump : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_turn_fresh_jump", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>Fresh input of the turn before.</summary>
    public required long PreviousFreshInput { get; init; }

    /// <summary>How many times larger it became.</summary>
    public required double Factor { get; init => field = StoreValue.Finite("session_context_turn_fresh_jump", "factor", value); }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$previousFreshInput", SqliteType.Integer).Value = PreviousFreshInput;
        parameters.Add("$factor", SqliteType.Real).Value = Factor;
    }
}

/// <summary>Stores the tokens of one turn that left the context.</summary>
[StoreSql("INSERT INTO session_context_turn_non_resident (session_id, position, tokens) VALUES ($sessionId, $position, $tokens);")]
internal sealed record InsertSessionContextTurnNonResident : IStoreStatement
{
    /// <summary>Session the value belongs to.</summary>
    public required string SessionId { get; init => field = StoreValue.Text("session_context_turn_non_resident", "session_id", value); }

    /// <summary>Position of the turn in the session.</summary>
    public required int Position { get; init; }

    /// <summary>The tokens.</summary>
    public required long Tokens { get; init; }

    /// <inheritdoc />
    public void Bind(SqliteParameterCollection parameters)
    {
        parameters.Add("$sessionId", SqliteType.Text).Value = SessionId;
        parameters.Add("$position", SqliteType.Integer).Value = Position;
        parameters.Add("$tokens", SqliteType.Integer).Value = Tokens;
    }
}
