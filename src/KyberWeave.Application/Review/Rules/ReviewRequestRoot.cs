using System.Diagnostics.CodeAnalysis;
using System.Security;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Review;

namespace KyberWeave.Application.Review.Rules;

/// <summary>Turns the path a person typed into the repository root, or into the refusal to return.</summary>
internal static class ReviewRequestRoot
{
    internal static bool TryResolve(
        string path,
        IFileSystem files,
        IPathResolver paths,
        IProcessEnvironment environment,
        out string root,
        [NotNullWhen(false)] out ReviewCommandResult? refused)
    {
        try
        {
            root = paths.GetFullPath(path, environment.CurrentDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            root = string.Empty;
            refused = ReviewCommandResultFactory.Refused($"{ReviewDiagnosticCodes.InvalidInput}: Cannot resolve path '{path}': {ex.Message}");
            return false;
        }

        refused = files.DirectoryExists(root)
            ? null
            : ReviewCommandResultFactory.Refused($"{ReviewDiagnosticCodes.InvalidInput}: '{root}' is not a directory");
        return refused is null;
    }
}
