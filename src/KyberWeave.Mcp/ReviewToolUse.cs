using System.Text.Json;
using KyberWeave.Application.Review.Skeptic;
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
    private static string? RootOf(CallToolRequestParams call, IServiceProvider? services) =>
        call.Arguments?.TryGetValue("projectPath", out JsonElement named) == true && named.ValueKind == JsonValueKind.String && Path.IsPathFullyQualified(named.GetString()!)
            ? named.GetString()
            : services?.GetService<DocsHostRoot>()?.Path;

    private static bool HasFailed(CallToolResult answer) =>
        answer.IsError == true || answer.Content.OfType<TextContentBlock>().Any(text => text.Text.Contains(ReturnStatus.ToolFailureLine, StringComparison.Ordinal));
}
