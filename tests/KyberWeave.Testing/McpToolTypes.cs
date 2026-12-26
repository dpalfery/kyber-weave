using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>Checks and lists the MCP tools an assembly declares through the SDK's attributes.</summary>
internal static class McpToolTypes
{
    /// <summary>Asserts that every tool type an assembly advertises can be built from a server's container.</summary>
    internal static void AssertEachResolves(IServiceProvider provider, Assembly assembly)
    {
        Type[] toolTypes = assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(toolTypes);
        foreach (Type toolType in toolTypes)
        {
            // The SDK's own construction path (`McpServerBuilderExtensions.CreateTarget`): resolving the type itself
            // is not enough, because a tool type is never registered — it is built per call, from this container.
            Assert.NotNull(ActivatorUtilities.CreateInstance(provider, toolType));
        }
    }

    /// <summary>The names of the tools one tool type declares, in ordinal order.</summary>
    internal static string[] DeclaredNames(Type toolType) =>
        [.. toolType
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>())
            .Where(attribute => attribute is not null)
            .Select(attribute => attribute!.Name!)
            .Order(StringComparer.Ordinal)];
}
