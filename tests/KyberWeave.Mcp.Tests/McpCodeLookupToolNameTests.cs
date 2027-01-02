using System.Reflection;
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
    [InlineData("code_find_symbol_definition")]
    [InlineData("code_list_callers_of_symbol")]
    [InlineData("code_read_symbol_source")]
    [InlineData("code_show_impact_of_changing_symbol")]
    [InlineData("code_trace_call_path_between_symbols")]
    [InlineData("code_find_writes_to_member")]
    [InlineData("code_list_ways_out_of_method")]
    [InlineData("code_compare_json_fields_with_recordings")]
    [InlineData("code_list_every_mention_of_name")]
    public void TheCodeLookupToolIsRegisteredUnderItsName(string toolName)
    {
        MethodInfo? method = typeof(DocsTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .SingleOrDefault(candidate => candidate.GetCustomAttribute<McpServerToolAttribute>()?.Name == toolName);

        Assert.True(method is not null, $"DocsTools must expose an MCP tool named '{toolName}'.");
        Assert.True(method!.GetCustomAttribute<McpServerToolAttribute>()!.ReadOnly);
    }
}
