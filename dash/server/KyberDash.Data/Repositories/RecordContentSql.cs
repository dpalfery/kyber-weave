using KyberDash.Core.Exceptions;
using KyberDash.Data.Collector;

namespace KyberDash.Data.Repositories;

/// <summary>The statements that store a record's content parts and tool definitions.</summary>
internal static class RecordContentSql
{
    internal static void AppendContentParts(SqlBatch batch, string spanId, IReadOnlyList<CollectedContentPart>? parts)
    {
        if (parts is null)
        {
            return;
        }

        HashSet<int> seenPositions = [];
        foreach (CollectedContentPart part in parts)
        {
            ArgumentNullException.ThrowIfNull(part);
            if (!seenPositions.Add(part.Position))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate content_part position {SqlText.IntSql(part.Position)} on record '{spanId}'.");
            }

            if ((part.PlainText is not null) == (part.Withheld is not null))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"content_part at position {SqlText.IntSql(part.Position)} must specify exactly one of PlainText or Withheld.");
            }

            string bucket = StoredVocabulary.FormatContentBucket(part.Bucket);
            string partSpanParam = batch.Add(spanId);
            string partPositionParam = batch.Add(part.Position);
            string bucketParam = batch.Add(bucket);
            batch.Append($"INSERT INTO content_part (span_id, position, bucket) VALUES ({partSpanParam}, {partPositionParam}, {bucketParam});\n");

            if (part.PlainText is not null)
            {
                string partText = SqlText.GuardedText("content_part_text", "part_text", part.PlainText);
                string textSpanParam = batch.Add(spanId);
                string textPositionParam = batch.Add(part.Position);
                string partTextParam = batch.Add(partText);
                batch.Append($"INSERT INTO content_part_text (span_id, position, part_text) VALUES ({textSpanParam}, {textPositionParam}, {partTextParam});\n");
            }
            else if (part.Withheld is not null)
            {
                string withheldSpanParam = batch.Add(spanId);
                string withheldPositionParam = batch.Add(part.Position);
                string utf8Param = batch.Add(part.Withheld.Utf8Bytes);
                string charactersParam = batch.Add(part.Withheld.Characters);
                string measuredTokensParam = batch.Add(part.Withheld.MeasuredTokens);
                batch.Append(
                    $"INSERT INTO content_part_withheld (span_id, position, utf8_bytes, characters, measured_tokens) VALUES ({withheldSpanParam}, {withheldPositionParam}, {utf8Param}, {charactersParam}, {measuredTokensParam});\n");
                if (part.Withheld.Tokenizer is string tokenizer)
                {
                    string tokenizerValue = SqlText.GuardedText("content_part_withheld_tokenizer", "tokenizer", tokenizer);
                    string tokenizerSpanParam = batch.Add(spanId);
                    string tokenizerPositionParam = batch.Add(part.Position);
                    string tokenizerParam = batch.Add(tokenizerValue);
                    string isModelOwnParam = batch.Add(part.Withheld.TokenizerIsModelOwn ? 1 : 0);
                    batch.Append(
                        $"INSERT INTO content_part_withheld_tokenizer (span_id, position, tokenizer, is_model_own) VALUES ({tokenizerSpanParam}, {tokenizerPositionParam}, {tokenizerParam}, {isModelOwnParam});\n");
                }
            }

            if (part.ReportedTokens.HasValue)
            {
                string reportedSpanParam = batch.Add(spanId);
                string reportedPositionParam = batch.Add(part.Position);
                string reportedTokensParam = batch.Add(part.ReportedTokens.Value);
                batch.Append(
                    $"INSERT INTO content_part_reported_tokens (span_id, position, token_count) VALUES ({reportedSpanParam}, {reportedPositionParam}, {reportedTokensParam});\n");
            }

            if (part.Server is not null)
            {
                string serverValue = SqlText.GuardedText("content_part_server", "server_name", part.Server);
                string serverSpanParam = batch.Add(spanId);
                string serverPositionParam = batch.Add(part.Position);
                string serverParam = batch.Add(serverValue);
                batch.Append($"INSERT INTO content_part_server (span_id, position, server_name) VALUES ({serverSpanParam}, {serverPositionParam}, {serverParam});\n");
            }

            if (part.Role is not null)
            {
                string roleValue = SqlText.GuardedText("content_part_role", "role_name", part.Role);
                string roleSpanParam = batch.Add(spanId);
                string rolePositionParam = batch.Add(part.Position);
                string roleParam = batch.Add(roleValue);
                batch.Append($"INSERT INTO content_part_role (span_id, position, role_name) VALUES ({roleSpanParam}, {rolePositionParam}, {roleParam});\n");
            }

            if (part.Resident.HasValue)
            {
                string residentSpanParam = batch.Add(spanId);
                string residentPositionParam = batch.Add(part.Position);
                string residentParam = batch.Add(part.Resident.Value ? 1 : 0);
                batch.Append(
                    $"INSERT INTO content_part_residency (span_id, position, is_resident) VALUES ({residentSpanParam}, {residentPositionParam}, {residentParam});\n");
            }

            if (part.OriginalUtf8BytesWhenTruncated.HasValue)
            {
                string truncationSpanParam = batch.Add(spanId);
                string truncationPositionParam = batch.Add(part.Position);
                string truncationBytesParam = batch.Add(part.OriginalUtf8BytesWhenTruncated.Value);
                batch.Append(
                    $"INSERT INTO content_part_truncation (span_id, position, original_utf8_bytes) VALUES ({truncationSpanParam}, {truncationPositionParam}, {truncationBytesParam});\n");
            }
        }
    }

    internal static void AppendToolDefinitions(SqlBatch batch, string spanId, IReadOnlyList<CollectedToolDefinition>? definitions)
    {
        if (definitions is null)
        {
            return;
        }

        HashSet<int> seenPositions = [];
        foreach (CollectedToolDefinition definition in definitions)
        {
            ArgumentNullException.ThrowIfNull(definition);
            if (!seenPositions.Add(definition.Position))
            {
                throw new DashValidationException(
                    StoreErrorCodes.ConstraintViolatedCode,
                    $"Duplicate tool_definition position {SqlText.IntSql(definition.Position)} on record '{spanId}'.");
            }

            string toolNameValue = SqlText.GuardedText("tool_definition", "tool_name", definition.ToolName);
            string definitionSpanParam = batch.Add(spanId);
            string positionParam = batch.Add(definition.Position);
            string toolNameParam = batch.Add(toolNameValue);
            string schemaTokensParam = batch.Add(definition.SchemaTokens);
            batch.Append(
                $"INSERT INTO tool_definition (span_id, position, tool_name, schema_tokens) VALUES ({definitionSpanParam}, {positionParam}, {toolNameParam}, {schemaTokensParam});\n");

            if (definition.Tokenizer is string tokenizer)
            {
                string tokenizerValue = SqlText.GuardedText("tool_definition_tokenizer", "tokenizer", tokenizer);
                string tokenizerSpanParam = batch.Add(spanId);
                string tokenizerPositionParam = batch.Add(definition.Position);
                string tokenizerParam = batch.Add(tokenizerValue);
                string isModelOwnParam = batch.Add(definition.TokenizerIsModelOwn ? 1 : 0);
                batch.Append(
                    $"INSERT INTO tool_definition_tokenizer (span_id, position, tokenizer, is_model_own) VALUES ({tokenizerSpanParam}, {tokenizerPositionParam}, {tokenizerParam}, {isModelOwnParam});\n");
            }

            if (definition.Server is not null)
            {
                string serverValue = SqlText.GuardedText("tool_definition_server", "server_name", definition.Server);
                string serverSpanParam = batch.Add(spanId);
                string serverPositionParam = batch.Add(definition.Position);
                string serverParam = batch.Add(serverValue);
                batch.Append(
                    $"INSERT INTO tool_definition_server (span_id, position, server_name) VALUES ({serverSpanParam}, {serverPositionParam}, {serverParam});\n");
            }
        }
    }
}
