using System.Text.Json;

namespace KyberWeave.Core.Squad.Deployment;

/// <summary>Writes a text value as a YAML scalar in the files Squad records: its lock and its canonical profile snapshots.</summary>
internal static class SquadYamlScalar
{
    /// <summary>The value unquoted when YAML reads it back as the same text, else double quoted.</summary>
    /// <param name="value">The value to write.</param>
    internal static string Format(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > 0 &&
            value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or '/') &&
            value is not "null" and not "Null" and not "NULL" and
                not "true" and not "True" and not "TRUE" and
                not "false" and not "False" and not "FALSE" and not "~")
            return value;

        // A JSON double-quoted string is also a valid YAML double-quoted scalar, so values with
        // spaces, brackets, or parentheses stay exact without a hand-rolled quoting rule.
        return JsonSerializer.Serialize(value);
    }
}
