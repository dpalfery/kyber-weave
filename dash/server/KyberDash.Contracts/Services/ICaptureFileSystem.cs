namespace KyberDash.Contracts.Services;

/// <summary>
/// Writable file-system seam for KyberDash-owned capture plugin trees and receipts.
/// </summary>
public interface ICaptureFileSystem
{
    /// <summary>Returns <see langword="true"/> when <paramref name="path"/> exists as a file.</summary>
    /// <param name="path">File path to check.</param>
    bool FileExists(string path);

    /// <summary>Returns <see langword="true"/> when <paramref name="path"/> exists as a directory.</summary>
    /// <param name="path">Directory path to check.</param>
    bool DirectoryExists(string path);

    /// <summary>Reads the UTF-8 text of <paramref name="path"/>.</summary>
    /// <param name="path">File path to read.</param>
    /// <param name="content">File text when the read succeeds.</param>
    /// <returns><see langword="true"/> when the file was read.</returns>
    bool TryReadAllText(string path, out string content);

    /// <summary>Creates <paramref name="path"/> and any missing parents.</summary>
    /// <param name="path">Directory path to create.</param>
    void CreateDirectory(string path);

    /// <summary>Writes <paramref name="content"/> as UTF-8, creating parent directories.</summary>
    /// <param name="path">File path to write.</param>
    /// <param name="content">Text to write.</param>
    void WriteAllText(string path, string content);

    /// <summary>Deletes the file at <paramref name="path"/> when it exists.</summary>
    /// <param name="path">File path to delete.</param>
    void DeleteFile(string path);
}
