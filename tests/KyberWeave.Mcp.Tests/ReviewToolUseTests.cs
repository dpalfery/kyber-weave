using System.Text;
using System.Text.Json;
using KyberWeave.Application.Review.Skeptic;
using KyberWeave.Contracts.Paths;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Configuration;
using KyberWeave.Domain.Review.Skeptic;
using KyberWeave.Tests;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Xunit;

namespace KyberWeave.Mcp.Tests;

/// <summary>A call to the docs server counts for the review of the checkout it is about, and its answer stays the same.</summary>
public sealed class ReviewToolUseTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();

    public void Dispose() => _services.Dispose();

    [Fact(Timeout = 30_000)]
    public async Task EveryCallOfAReviewIsCountedWithItsOutcome()
    {
        SkepticWorkFolder folder = _services.Get<SkepticWorkFolder>();
        string work = folder.Create(_services.Root);
        folder.Save(work, new SkepticReviewState(
            _services.Root, new SkepticRequest(_services.Root, null, null, false), "code", new ReviewSkeptic(), SkepticStage.Reading, [new SkepticJob("code1", SkepticPart.Code, [], 1)]));
        string other = Path.Combine(_services.Files.Root, "elsewhere");

        string written = await CallAsync(
            TestContext.Current.CancellationToken,
            Call(2, "code_read_symbol_source", "good", null),
            Call(3, "code_read_symbol_source", "bad", _services.Root),
            Call(4, "code_read_symbol_source", "throw", null),
            Call(5, "code_read_symbol_source", "good", other),
            Call(6, "code_read_symbol_source", "good", "elsewhere"),
            Call(7, "code_read_symbol_source", "good", "."));

        Assert.Equal([1L, 2L, 3L, 4L, 5L, 6L, 7L], JsonRpcOutput.AnsweredIds(written).Order());
        Assert.Contains("the answer", written, StringComparison.Ordinal);
        Assert.Contains("4× `code_read_symbol_source` (2 without an answer)", _services.Get<SkepticToolLog>().Describe(work), StringComparison.Ordinal);
    }

    private static string Call(int id, string tool, string answer, string? projectPath) => JsonSerializer.Serialize(new
    {
        jsonrpc = "2.0",
        id,
        method = "tools/call",
        @params = new { name = tool, arguments = projectPath is null ? (object)new { answer } : new { answer, projectPath } }
    });

    private async Task<string> CallAsync(CancellationToken cancellationToken, params string[] calls)
    {
        const string hello =
            """
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"check","version":"0"}}}
            {"jsonrpc":"2.0","method":"notifications/initialized"}

            """;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(hello.ReplaceLineEndings("\n") + string.Join('\n', calls) + "\n"));
        using MemoryStream output = new();
        await using DrainingStreamServerTransport transport = new(input, output);
        McpServerOptions options = new()
        {
            ToolCollection = [McpServerTool.Create((string answer, string? projectPath = null) => Answer(answer), new McpServerToolCreateOptions { Name = "code_read_symbol_source" })]
        };
        options.Filters.Request.CallToolFilters.Add(ReviewToolUse.Count);
        ServiceCollection registered = [];
        registered.AddSingleton(_services.Get<SkepticToolLog>());
        registered.AddSingleton(new DocsHostRoot(_services.Root));
        registered.AddSingleton<IPathResolver>(_services.Paths);
        registered.AddSingleton<IProcessEnvironment>(_services.Environment);
        await using ServiceProvider provider = registered.BuildServiceProvider();
        await using McpServer server = McpServer.Create(transport, options, serviceProvider: provider);
        await server.RunAsync(cancellationToken);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static string Answer(string kind) => kind switch
    {
        "good" => "the answer",
        "bad" => $"provenance\n{ReturnStatus.ToolFailureLine}\ntool: codegraph",
        _ => throw new InvalidOperationException("it broke")
    };
}
