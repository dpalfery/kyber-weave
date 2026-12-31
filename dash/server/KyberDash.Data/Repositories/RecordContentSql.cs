using KyberDash.Core.Exceptions;
using KyberDash.Core.Repositories;
using KyberDash.Data.Collector;
using KyberDash.Data.Repositories.Statements;

namespace KyberDash.Data.Repositories;

/// <summary>The statements that store a record's content parts and tool definitions.</summary>
internal static class RecordContentSql
{
    internal static void AppendContentParts(List<IStoreStatement> batch, string spanId, IReadOnlyList<CollectedContentPart>? parts)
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

            batch.Add(new InsertContentPart { SpanId = spanId, Position = part.Position, Bucket = part.Bucket });
            if (part.PlainText is not null)
            {
                batch.Add(new InsertContentPartText { SpanId = spanId, Position = part.Position, PartText = part.PlainText });
            }
            else if (part.Withheld is not null)
            {
                AppendWithheld(batch, spanId, part.Position, part.Withheld);
            }

            AppendPartDetails(batch, spanId, part);
        }
    }

    internal static void AppendToolDefinitions(List<IStoreStatement> batch, string spanId, IReadOnlyList<CollectedToolDefinition>? definitions)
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

            batch.Add(new InsertToolDefinition
            {
                SpanId = spanId,
                Position = definition.Position,
                ToolName = definition.ToolName,
                SchemaTokens = definition.SchemaTokens,
            });
            if (definition.Tokenizer is not null)
            {
                batch.Add(new InsertToolDefinitionTokenizer
                {
                    SpanId = spanId,
                    Position = definition.Position,
                    Tokenizer = definition.Tokenizer,
                    IsModelOwn = definition.TokenizerIsModelOwn,
                });
            }

            if (definition.Server is not null)
            {
                batch.Add(new InsertToolDefinitionServer { SpanId = spanId, Position = definition.Position, ServerName = definition.Server });
            }
        }
    }

    private static void AppendWithheld(List<IStoreStatement> batch, string spanId, int position, CollectedWithheldText withheld)
    {
        batch.Add(new InsertContentPartWithheld
        {
            SpanId = spanId,
            Position = position,
            Utf8Bytes = withheld.Utf8Bytes,
            Characters = withheld.Characters,
            MeasuredTokens = withheld.MeasuredTokens,
        });
        if (withheld.Tokenizer is not null)
        {
            batch.Add(new InsertContentPartWithheldTokenizer
            {
                SpanId = spanId,
                Position = position,
                Tokenizer = withheld.Tokenizer,
                IsModelOwn = withheld.TokenizerIsModelOwn,
            });
        }
    }

    private static void AppendPartDetails(List<IStoreStatement> batch, string spanId, CollectedContentPart part)
    {
        if (part.ReportedTokens is long tokens)
        {
            batch.Add(new InsertContentPartReportedTokens { SpanId = spanId, Position = part.Position, TokenCount = tokens });
        }

        if (part.Server is not null)
        {
            batch.Add(new InsertContentPartServer { SpanId = spanId, Position = part.Position, ServerName = part.Server });
        }

        if (part.Role is not null)
        {
            batch.Add(new InsertContentPartRole { SpanId = spanId, Position = part.Position, RoleName = part.Role });
        }

        if (part.Resident is bool resident)
        {
            batch.Add(new InsertContentPartResidency { SpanId = spanId, Position = part.Position, IsResident = resident });
        }

        if (part.OriginalUtf8BytesWhenTruncated is long originalBytes)
        {
            batch.Add(new InsertContentPartTruncation { SpanId = spanId, Position = part.Position, OriginalUtf8Bytes = originalBytes });
        }
    }
}
