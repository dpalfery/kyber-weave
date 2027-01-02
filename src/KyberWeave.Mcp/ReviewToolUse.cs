using System.Text.Json;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace KyberWeave.Mcp;

/// <summary>Tells a code review under way which tools its workers call. Outside a review it does nothing.</summary>
internal static class ReviewToolUse
{
    /// <summary>Wraps every tool call.</summary>
    /// <param name="next">Answers the call.</param>
    /// <returns>A handler that gives the same answer.</returns>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Count(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (request, cancellationToken) =>
        {
            CallToolResult? answer = null;
            try
            {
                answer = await next(request, cancellationToken).ConfigureAwait(false);
                return answer;
            }
            finally
            {
                if (request.Params is { } call && RootOf(call, request.Services) is { } root)
                    request.Services?.GetService<SkepticToolLog>()?.Record(root, call.Name, answer is null || HasFailed(answer));
            }
        };

    /// <summary>The checkout a call is about: the one it names, or the one this server is bound to.</summary>
    /// <remarks>A relative path means the folder this server runs in, as it does for the tools themselves.</remarks>
    private static string? RootOf(CallToolRequestParams call, IServiceProvider? services)
    {
        if (call.Arguments?.TryGetValue("projectPath", out JsonElement given) != true || given.ValueKind != JsonValueKind.String || given.GetString()!.Trim() is not { Length: > 0 } named)
            return services?.GetService<DocsHostRoot>()?.Path;
        if (services?.GetService<IPathResolver>() is not { } paths || services.GetService<IProcessEnvironment>() is not { } environment)
            return null;

        try
        {
            return paths.GetFullPath(named, environment.CurrentDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // The tool has refused it already, so the call is about no checkout.
            return null;
        }
    }

    private static bool HasFailed(CallToolResult answer) =>
        answer.IsError == true || answer.Content.OfType<TextContentBlock>().Any(text => text.Text.Contains(ReturnStatus.ToolFailureLine, StringComparison.Ordinal));
}
