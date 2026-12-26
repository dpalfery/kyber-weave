using System.Text.Json;

namespace KyberWeave.Core.Squad.Deployment;

/// <summary>The strict field checks Squad runs on the JSON documents it records before it trusts them.</summary>
internal static class SquadJsonFields
{
    /// <summary>Refuses an element that is no object, repeats a field, holds a null, or lacks or adds a field.</summary>
    /// <param name="element">The element to check.</param>
    /// <param name="expected">The fields it must have.</param>
    /// <param name="subject">What the element is, for the message.</param>
    /// <param name="optional">The fields it may have as well.</param>
    internal static void RequireExact(
        JsonElement element,
        IReadOnlyCollection<string> expected,
        string subject,
        IReadOnlyCollection<string>? optional = null)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Squad {subject} must be an object.");

        HashSet<string> actual = new(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!actual.Add(property.Name))
                throw new InvalidDataException($"Squad {subject} contains duplicate field '{property.Name}'.");
            if (property.Value.ValueKind == JsonValueKind.Null)
                throw new InvalidDataException($"Squad {subject} field '{property.Name}' cannot be null.");
        }

        HashSet<string> allowed = new(expected, StringComparer.Ordinal);
        if (optional is not null)
            allowed.UnionWith(optional);

        string[] missing = expected.Where(field => !actual.Contains(field)).ToArray();
        string[] unknown = actual.Where(field => !allowed.Contains(field)).ToArray();
        if (missing.Length > 0 || unknown.Length > 0)
            throw new InvalidDataException(
                $"Squad {subject} has missing or unknown fields. " +
                $"Missing: {string.Join(", ", missing)}; unknown: {string.Join(", ", unknown)}.");
    }

    /// <summary>Refuses a field whose value is not one of the tokens Squad itself writes for it.</summary>
    /// <param name="element">The object that has the field.</param>
    /// <param name="propertyName">The field.</param>
    /// <param name="allowedValues">The canonical tokens.</param>
    /// <param name="subject">What the element is, for the message.</param>
    internal static void RequireCanonicalEnum(
        JsonElement element,
        string propertyName,
        IReadOnlyCollection<string> allowedValues,
        string subject)
    {
        JsonElement value = element.GetProperty(propertyName);
        if (value.ValueKind != JsonValueKind.String ||
            value.GetString() is not { } token ||
            !allowedValues.Contains(token))
            throw new InvalidDataException(
                $"Squad {subject} field '{propertyName}' must use its canonical enum token.");
    }
}
