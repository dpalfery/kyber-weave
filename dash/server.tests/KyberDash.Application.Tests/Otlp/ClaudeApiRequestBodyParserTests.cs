using KyberDash.Data.Collector;
using KyberDash.Data.Harnesses.Claude;
using Xunit;

namespace KyberDash.Application.Tests.Otlp;

/// <summary>Tests for the tool definitions <see cref="ClaudeApiRequestBodyParser"/> reads from a request body.</summary>
public class ClaudeApiRequestBodyParserTests
{
    /// <summary>
    /// A tool's server is the one the body states, else the one its MCP name carries; a blank or JSON-shaped
    /// server counts as not stated, because the store refuses such text.
    /// </summary>
    [Theory]
    [InlineData("""{"name":"mcp__docs__lookup","server":"kw-docs"}""", "kw-docs")]
    [InlineData("""{"name":"mcp__docs__lookup"}""", "docs")]
    [InlineData("""{"name":"mcp__docs__lookup","server":""}""", "docs")]
    [InlineData("""{"name":"Bash","server":"  "}""", null)]
    [InlineData("""{"name":"Bash","server":"{}"}""", null)]
    [InlineData("""{"name":"Bash"}""", null)]
    public void Parse_ResolvesTheToolServer(string tool, string? expected)
    {
        ClaudeApiRequestBody body = ClaudeApiRequestBodyParser.Parse($$"""{"tools":[{{tool}}]}""", "claude-sonnet-5-5");

        Assert.Equal(expected, Assert.Single(body.ToolDefinitions).Server);
    }

    /// <summary>A tool whose name the store would refuse is skipped, and the tools around it are kept.</summary>
    [Fact]
    public void Parse_SkipsAToolWhoseNameIsJsonText()
    {
        ClaudeApiRequestBody body = ClaudeApiRequestBodyParser.Parse(
            """{"tools":[{"name":"Bash"},{"name":"[1]"},{"name":"Read"}]}""",
            "claude-sonnet-5-5");

        Assert.Equal([(0, "Bash"), (1, "Read")], body.ToolDefinitions.Select(static t => (t.Position, t.ToolName)));
    }
}
