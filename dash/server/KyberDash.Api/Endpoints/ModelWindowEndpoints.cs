using KyberDash.Contracts.Services;
using KyberDash.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace KyberDash.Api.Endpoints;

/// <summary>Maps the routes that show and refresh the public model list.</summary>
internal static class ModelWindowEndpoints
{
    /// <summary>Maps the two routes under the dashboard group.</summary>
    /// <param name="kyber">The dashboard's route group.</param>
    internal static void MapModelWindowEndpoints(this RouteGroupBuilder kyber)
    {
        kyber.MapGet("/model-catalog", Status);
        kyber.MapPost("/model-catalog/refresh", RefreshAsync);
    }

    private static IResult Status(IModelWindowService modelWindows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modelWindows);
        cancellationToken.ThrowIfCancellationRequested();
        return DashHttp.NoStoreJson(StatusCodes.Status200OK, modelWindows.GetStatus());
    }

    private static async Task<IResult> RefreshAsync(
        HttpRequest request,
        IModelWindowService modelWindows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(modelWindows);
        if (!DashHttp.IsAllowedMutation(request))
            return DashHttp.Error(StatusCodes.Status403Forbidden, DashEndpointMappings.MutationForbiddenMessage);

        (ModelWindowRefreshReport? report, JobOutcome job) = await modelWindows.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return report is null
            ? DashEndpointMappings.JobOutcomeResult(job)
            : DashHttp.NoStoreJson(StatusCodes.Status200OK, report);
    }
}
