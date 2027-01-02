using System.Globalization;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Names files in a sentence.</summary>
internal static class FileNames
{
    private const int Named = 3;

    /// <summary>The first files by name, and how many more there are.</summary>
    /// <param name="paths">The files.</param>
    internal static string Short(IReadOnlyList<string> paths) => string.Create(
        CultureInfo.InvariantCulture,
        $"{string.Join(", ", paths.Take(Named).Select(path => $"`{path}`"))}{(paths.Count > Named ? $" and {paths.Count - Named} more" : string.Empty)}");
}
