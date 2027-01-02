using System.Globalization;
using System.Text;

namespace KyberWeave.Core.Review;

/// <summary>Reads the C-style quoting git puts around a path that holds a quote, a backslash or a control character.</summary>
internal static class GitQuotedPath
{
    /// <summary>The path a diff header names. A path that is not quoted comes back as it is.</summary>
    /// <param name="text">The header's path, with its prefix.</param>
    internal static string Read(string text)
    {
        if (text.Length < 2 || text[0] != '"' || text[^1] != '"')
            return text;

        // Octal escapes are bytes, and one character can need several of them, so the path is decoded at the end.
        ReadOnlySpan<char> quoted = text.AsSpan(1, text.Length - 2);
        List<byte> bytes = [];
        while (!quoted.IsEmpty)
        {
            int escape = quoted.IndexOf('\\');
            ReadOnlySpan<char> plain = escape < 0 ? quoted : quoted[..escape];
            bytes.AddRange(Encoding.UTF8.GetBytes(plain.ToString()));
            quoted = quoted[plain.Length..];
            if (quoted.IsEmpty)
                break;

            if (quoted.Length == 1)
                throw new InvalidOperationException($"the diff quotes a path that ends inside an escape: {text}");

            if (quoted.Length >= 4
                && quoted[1] is >= '0' and <= '3'
                && quoted[2] is >= '0' and <= '7'
                && quoted[3] is >= '0' and <= '7')
            {
                bytes.Add((byte)(((quoted[1] - '0') << 6) | ((quoted[2] - '0') << 3) | (quoted[3] - '0')));
                quoted = quoted[4..];
                continue;
            }

            bytes.Add(quoted[1] switch
            {
                'a' => (byte)'\a',
                'b' => (byte)'\b',
                't' => (byte)'\t',
                'n' => (byte)'\n',
                'v' => (byte)'\v',
                'f' => (byte)'\f',
                'r' => (byte)'\r',
                '"' => (byte)'"',
                '\\' => (byte)'\\',
                char other => throw new InvalidOperationException(
                    string.Create(CultureInfo.InvariantCulture, $"the diff quotes a path with the unknown escape '\\{other}': {text}"))
            });
            quoted = quoted[2..];
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }
}
