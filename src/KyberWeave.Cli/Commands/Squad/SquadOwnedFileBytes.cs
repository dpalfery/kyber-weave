using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Squad.Deployment;

namespace KyberWeave.Cli.Commands.Squad;

/// <summary>Reads the deployed files a preset change rewrites.</summary>
internal static class SquadOwnedFileBytes
{
    /// <summary>The deployed file's bytes, or null when it is no longer there.</summary>
    /// <param name="files">The file system.</param>
    /// <param name="pathSemantics">The file system's containment and canonical spelling rules.</param>
    /// <param name="receipt">The receipt that owns the file.</param>
    /// <param name="anchorRoot">The root the deployment is anchored to.</param>
    /// <param name="scope">The deployment's scope.</param>
    /// <param name="globalRoots">Resolves each target's global root.</param>
    /// <param name="file">The owned file.</param>
    internal static byte[]? ReadOrNull(
        IFileSystem files,
        IFileSystemPathSemantics pathSemantics,
        SquadReceipt receipt,
        string anchorRoot,
        SquadDeploymentScope scope,
        ISquadGlobalRootResolver globalRoots,
        SquadOwnedFile file)
    {
        string physicalPath = scope == SquadDeploymentScope.Global
            ? SquadDeploymentPlanRules.ResolveOwnedFilePath(receipt, anchorRoot, globalRoots, file, pathSemantics)
            : Path.Combine(anchorRoot, file.RelativePath);
        return files.FileExists(physicalPath) ? files.ReadAllBytes(physicalPath) : null;
    }
}
