using KyberWeave.Cli.Commands.Docs;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Docs.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Testing;

namespace KyberWeave.Tests;

/// <summary>Runs the MCP wiring verbs against an in-memory host's repository and returns what the operator read.</summary>
internal static class DocsMcpWiringVerbs
{
    /// <summary>Runs <c>docs mcp-wire</c>.</summary>
    internal static CapturedConsoleExecution<int> Wire(
        MemoryDocsHost host,
        IServiceProvider container,
        string targets,
        bool dryRun = false) =>
        Run(console => new DocsMcpWireCommand(
            container.GetRequiredService<IMcpWiringService>(),
            container.GetRequiredService<IKyberWeaveConfigRepository>(),
            host.Files,
            host.Paths,
            host.Environment,
            console).Execute(
            null!,
            new DocsMcpWireSettings { Path = host.Repo, Target = targets, DryRun = dryRun }));

    /// <summary>Runs <c>docs mcp-unwire</c>.</summary>
    internal static CapturedConsoleExecution<int> Unwire(
        MemoryDocsHost host,
        IServiceProvider container,
        string targets) =>
        Run(console => new DocsMcpUnwireCommand(
            container.GetRequiredService<IMcpWiringService>(),
            container.GetRequiredService<IMcpWiringReceipts>(),
            host.Paths,
            host.Environment,
            console).Execute(
            null!,
            new DocsMcpUnwireSettings { Path = host.Repo, Target = targets }));

    /// <summary>Runs a command over a test console and returns what the operator read.</summary>
    internal static CapturedConsoleExecution<int> Run(Func<TestConsole, int> execute)
    {
        TestConsole console = new() { EmitAnsiSequences = false };
        int exit = execute(console);
        return new CapturedConsoleExecution<int>(exit, console.Output);
    }
}
