using System.Text.Json;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.FileSystem;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Core.Squad.Model;
using KyberWeave.Core.Squad.Validation;

namespace KyberWeave.Core.Squad.Rendering;

/// <summary>Reads a render's disk inputs from the Squad source tree and the user's Copilot config.</summary>
/// <param name="loader">Loads the Squad source when the request carries none.</param>
/// <param name="copilotProbe">Tells whether the Copilot config declares the operator channel server.</param>
/// <param name="overlay">Reads the operator channel overlay.</param>
/// <param name="baseline">Reads the shared worker baseline block from the source tree.</param>
/// <param name="files">Checks whether the request's source directory exists.</param>
/// <param name="processEnvironment">Reads the environment when the request carries no reader.</param>
public sealed class FileSquadRenderInputReader(
    ISquadSourceLoader loader,
    ICopilotMcpServerProbe copilotProbe,
    ISquadOperatorChannelOverlayFile overlay,
    ISquadWorkerBaselineFile baseline,
    IFileSystem files,
    IProcessEnvironment processEnvironment) : ISquadRenderInputReader
{
    /// <inheritdoc />
    public SquadRenderRequest Prepare(SquadRenderRequest request, ISquadGlobalRootResolver? globalRoots = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.DiskInputs is not null)
        {
            return request;
        }

        SquadSource? source = request.PreloadedSource;
        Exception? sourceFailure = null;
        if (source is null)
        {
            try
            {
                source = loader.Load(request.SourceDirectory);
            }
            catch (Exception exception) when (IsRenderInputFailure(exception))
            {
                sourceFailure = exception;
            }
        }

        string? baselineBlock = null;
        Exception? baselineFailure = null;
        try
        {
            baselineBlock = baseline.ReadBlock(request.SourceDirectory);
        }
        catch (Exception exception) when (IsRenderInputFailure(exception))
        {
            baselineFailure = exception;
        }

        ISquadGlobalRootResolver? roots = globalRoots is null ? null : new MemoizedSquadGlobalRoots(globalRoots);
        IReadOnlyDictionary<string, string?> variables = request.OperatorChannelEnvironment
            ?? SquadOperatorChannel.ReadEnvironment(processEnvironment.GetVariable);
        Func<string, string?> environment = name => variables.GetValueOrDefault(name);
        (bool declared, string? overlayText, Exception? overlayFailure, string? probedRoot) =
            ReadOperatorChannel(request, environment, roots, source);

        return request with
        {
            OperatorChannelEnvironment = variables,
            PreloadedSource = source,
            DiskInputs = new SquadRenderDiskInputs(
                sourceFailure,
                baselineBlock,
                baselineFailure,
                overlayText,
                overlayFailure,
                declared,
                probedRoot),
        };
    }

    private static bool IsRenderInputFailure(Exception exception) =>
        exception is SquadSourceValidationException or SquadRenderValidationException or JsonException or InvalidOperationException
        || FileFailure.Is(exception);

    private (bool Declared, string? OverlayText, Exception? OverlayFailure, string? ProbedRoot) ReadOperatorChannel(
        SquadRenderRequest request,
        Func<string, string?> environment,
        ISquadGlobalRootResolver? roots,
        SquadSource? source)
    {
        if (request.Scope != SquadDeploymentScope.Global
            || roots is null
            || !request.Targets.Contains(SquadTarget.Copilot)
            || !SquadOperatorChannel.IsGateOn(environment))
        {
            return (false, null, null, null);
        }

        SquadOperatorChannelServerName server = SquadOperatorChannel.ResolveServerName(environment);
        if (server.Name is not { } serverName)
        {
            return (false, null, null, null);
        }

        string copilotRoot;
        try
        {
            copilotRoot = roots.ResolveGlobalRoot(SquadTarget.Copilot);
        }
        catch (ArgumentException)
        {
            // The render resolves the same root and reports the failure itself.
            return (false, null, null, null);
        }

        if (!copilotProbe.HasServer(copilotRoot, serverName))
        {
            return (false, null, null, copilotRoot);
        }

        string overlaySourceDirectory = files.DirectoryExists(request.SourceDirectory)
            ? request.SourceDirectory
            : source?.RootPath ?? request.SourceDirectory;
        try
        {
            return (true, overlay.ReadText(overlaySourceDirectory), null, copilotRoot);
        }
        catch (SquadRenderValidationException exception)
        {
            return (true, null, exception, copilotRoot);
        }
    }
}
