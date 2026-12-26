namespace KyberDash.Application;

/// <summary>Reads the media type an OTLP request declares.</summary>
public static class OtlpMediaType
{
    /// <summary>Strips the parameters, such as a charset, from a content type.</summary>
    /// <param name="contentType">Request content type, with or without parameters.</param>
    /// <returns>The trimmed media type, or <see langword="null"/> when the request declared none.</returns>
    public static string? Parse(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return null;
        }

        int semicolon = contentType.IndexOf(';', StringComparison.Ordinal);
        return (semicolon >= 0 ? contentType[..semicolon] : contentType).Trim();
    }
}
