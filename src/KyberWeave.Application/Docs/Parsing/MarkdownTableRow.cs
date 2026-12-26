using System.Text.RegularExpressions;

namespace KyberWeave.Core.Docs.Parsing;

/// <summary>Splits one row of a Markdown pipe table.</summary>
internal static partial class MarkdownTableRow
{
    /// <summary>
    /// The row's trimmed cells. An escaped pipe stays in its cell, still escaped. As when GitHub renders a table, any
    /// backslash directly before a pipe escapes it, even one that follows another backslash.
    /// </summary>
    /// <param name="row">The table row, with or without its outer pipes.</param>
    internal static string[] Cells(string row)
    {
        string trimmed = row.Trim();
        if (trimmed.StartsWith('|'))
            trimmed = trimmed[1..];
        if (trimmed.EndsWith('|') && !trimmed.EndsWith("\\|", StringComparison.Ordinal))
            trimmed = trimmed[..^1];
        return [.. CellSeparator().Split(trimmed).Select(cell => cell.Trim())];
    }

    [GeneratedRegex(@"(?<!\\)\|", RegexOptions.CultureInvariant)]
    private static partial Regex CellSeparator();
}
