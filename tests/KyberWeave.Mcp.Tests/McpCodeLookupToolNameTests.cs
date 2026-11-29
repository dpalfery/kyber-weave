using System.Reflection;
using KyberWeave.Mcp;
using ModelContextProtocol.Server;
using Xunit;

namespace KyberWeave.Mcp.Tests;

/// <summary>
/// Pins that each narrow code-lookup tool is registered on the docs server under the name a client
/// binds to: the names the client sees come from the <c>[McpServerTool]</c> attributes, not from the
/// C# method names.
/// </summary>
public sealed class McpCodeLookupToolNameTests
{
    [Theory]
    [InlineData("docs_find_code_symbol")]
    [InlineData("docs_list_callers_of_code_symbol")]
    [InlineData("docs_read_code_symbol")]
    [InlineData("docs_show_impact_of_changing_code_symbol")]
    [InlineData("docs_trace_call_path_between_code_symbols")]
    [InlineData("docs_find_writes_to_code_member")]
    public void TheCodeLookupToolIsRegisteredUnderItsName(string toolName)
    {
        MethodInfo? method = typeof(DocsTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .SingleOrDefault(candidate => candidate.GetCustomAttribute<McpServerToolAttribute>()?.Name == toolName);

        Assert.True(method is not null, $"DocsTools must expose an MCP tool named '{toolName}'.");
        Assert.True(method!.GetCustomAttribute<McpServerToolAttribute>()!.ReadOnly);
    }
}
