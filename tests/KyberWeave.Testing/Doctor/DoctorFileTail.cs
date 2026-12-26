using System.Text;

namespace KyberWeave.Tests.Doctor;

/// <summary>The tail read the doctor's fake file systems share.</summary>
internal static class DoctorFileTail
{
    /// <summary>
    /// Mirrors the adapter: when the file is longer than the window it reads the last window, and the byte before the
    /// window says whether the window starts part-way through a line.
    /// </summary>
    /// <param name="bytes">The whole file.</param>
    /// <param name="maxBytes">The window's size.</param>
    /// <param name="firstLineIsPartial">True when the window starts part-way through a line.</param>
    /// <returns>The window's text.</returns>
    internal static string Read(byte[] bytes, long maxBytes, out bool firstLineIsPartial)
    {
        bool cut = bytes.Length > maxBytes;
        int start = cut ? (int)(bytes.Length - maxBytes) : 0;
        firstLineIsPartial = cut && bytes[start - 1] != (byte)'\n';
        return Encoding.UTF8.GetString(bytes, start, bytes.Length - start);
    }
}
