using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Application.Tests.Fakes;

/// <summary>Counts under the model's own tokenizer for <c>gpt*</c> models, a labelled stand-in otherwise.</summary>
public sealed class ModelChoosingTokenizer : ITextTokenizer
{
    /// <inheritdoc />
    public TokenCount Count(string text, string? model)
    {
        ArgumentNullException.ThrowIfNull(text);
        long words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LongLength;
        return model is not null && model.StartsWith("gpt", StringComparison.Ordinal)
            ? new TokenCount(words, "o200k_base", true)
            : new TokenCount(words, "claude-standin", false);
    }
}
