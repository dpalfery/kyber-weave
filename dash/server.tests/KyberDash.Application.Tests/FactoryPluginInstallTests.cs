using System.Text.Json;
using KyberDash.Application.Capture.Factory;
using KyberDash.Application.Tests.Fakes;
using KyberDash.Contracts.Services;
using Xunit;

namespace KyberDash.Application.Tests;

/// <summary>
/// Factory plugin install writes the Kyber-owned marketplace tree, asks Droid to install it,
/// stays idempotent, recovers a partial write, and reports a failed install as a failure.
/// </summary>
public sealed class FactoryPluginInstallTests
{
    [Fact]
    public async Task InstallWritesTheMarketplaceTreeAndAsksDroidToInstallIt()
    {
        Harness harness = Harness.Create();

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(0, exitCode);
        Assert.Contains("wrote", output, StringComparison.Ordinal);
        Assert.True(harness.Files.FileExists(Path.Combine(harness.MarketplaceRoot, ".factory-plugin", "marketplace.json")));
        Assert.True(harness.Files.FileExists(Path.Combine(harness.PluginRoot, "hooks", "hooks.json")));
        Assert.True(harness.Files.FileExists(harness.ReceiptPath));
        Assert.False(harness.Files.FileExists(harness.StagingPath));
        Assert.False(harness.Files.FileExists(Path.Combine(harness.StateDir, FactoryPluginBundle.ConsentFileName)));
        Assert.Contains(harness.Cli.Commands, static command => command.StartsWith("plugin marketplace add ", StringComparison.Ordinal));
        Assert.Contains("plugin install kyberdash-factory@kyberdash --scope user", harness.Cli.Commands);
    }

    [Fact]
    public async Task SecondInstallIsUnchangedAndRunsNoMutatingDroidCommand()
    {
        Harness harness = Harness.Create();
        _ = await harness.Capture.InstallPluginAsync(CaptureService.FactoryHarness, ifInstalled: false, configDir: null, stateDir: harness.StateDir);
        harness.Cli.Commands.Clear();
        harness.Files.WrittenPaths.Clear();

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(0, exitCode);
        Assert.Contains("unchanged", output, StringComparison.Ordinal);
        Assert.Empty(harness.Files.WrittenPaths);
        Assert.DoesNotContain(harness.Cli.Commands, static command => command.Contains("plugin install", StringComparison.Ordinal));
        Assert.DoesNotContain(harness.Cli.Commands, static command => command.Contains("plugin update", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PartialWriteLeavesAStagingReceiptAndTheNextInstallRecovers()
    {
        Harness harness = Harness.Create();
        harness.Files.SuccessfulWritesBeforeFailure = 1;

        (int firstExit, string firstOutput) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(1, firstExit);
        Assert.Contains("failed to write", firstOutput, StringComparison.Ordinal);
        Assert.True(harness.Files.FileExists(harness.StagingPath));
        Assert.False(harness.Files.FileExists(harness.ReceiptPath));
        harness.Files.SuccessfulWritesBeforeFailure = -1;

        (int retryExit, string retryOutput) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(0, retryExit);
        Assert.Contains("wrote", retryOutput, StringComparison.Ordinal);
        Assert.True(harness.Files.FileExists(harness.ReceiptPath));
        Assert.False(harness.Files.FileExists(harness.StagingPath));
    }

    [Fact]
    public async Task PersistentWriteFailureStaysRecoverableAndDoesNotClaimForeign()
    {
        Harness harness = Harness.Create();
        harness.Files.FailWrites = true;

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(1, exitCode);
        Assert.Contains("failed to write", output, StringComparison.Ordinal);
        Assert.DoesNotContain("foreign", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingDroidIsReportedAsAFailureAndDoesNotClaimUnchanged()
    {
        Harness harness = Harness.Create();
        harness.Cli.Available = false;

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("droid", output, StringComparison.OrdinalIgnoreCase);
        Assert.False(harness.Files.FileExists(harness.ReceiptPath));
    }

    [Theory]
    [InlineData("list-plugins", "could not read the Droid plugin registry")]
    [InlineData("list-marketplaces", "could not read the Droid marketplace registry")]
    [InlineData("add", "droid plugin marketplace add failed")]
    [InlineData("install", "droid plugin install failed")]
    public async Task FailedDroidOperationsAreReportedAsFailures(string command, string expected)
    {
        Harness harness = Harness.Create();
        harness.Cli.Failures[command] = new DroidCliResult(1, string.Empty, command + " refused");

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(1, exitCode);
        Assert.Contains(expected, output, StringComparison.Ordinal);
        Assert.Contains(command + " refused", output, StringComparison.Ordinal);
        Assert.DoesNotContain("unchanged", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedDroidUpdateIsReportedAsAFailure()
    {
        Harness harness = Harness.Create();
        _ = await harness.Capture.InstallPluginAsync(CaptureService.FactoryHarness, ifInstalled: false, configDir: null, stateDir: harness.StateDir);
        harness.Cli.Failures["update"] = new DroidCliResult(1, string.Empty, "update refused");

        string hooksPath = Path.Combine(harness.PluginRoot, "hooks", "hooks.json");
        string stale = "{ \"stale\": true }";
        harness.Files.Seed(hooksPath, stale);
        string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(stale)));
        harness.Files.Seed(
            harness.ReceiptPath,
            $$"""
            {
              "Version": 1,
              "Marketplace": "kyberdash",
              "Plugin": "kyberdash-factory@kyberdash",
              "Root": "{{harness.MarketplaceRoot.Replace("\\", "\\\\", StringComparison.Ordinal)}}",
              "Files": [
                { "Path": "kyberdash-factory/hooks/hooks.json", "Sha256": "{{digest}}" }
              ],
              "State": "ready"
            }
            """);

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(1, exitCode);
        Assert.Contains("droid plugin update failed", output, StringComparison.Ordinal);
        Assert.Contains("update refused", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DroidTimeoutIsReportedAsAFailure()
    {
        Harness harness = Harness.Create();
        harness.Cli.Failures["install"] = new DroidCliResult(124, string.Empty, "The process did not exit within the allotted timeout.");

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(1, exitCode);
        Assert.Contains("timed out", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IfInstalledSkipsWhenTheHarnessRegistryDoesNotHoldThePlugin()
    {
        Harness harness = Harness.Create();

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: true,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(0, exitCode);
        Assert.Contains("skipped-not-installed", output, StringComparison.Ordinal);
        Assert.False(harness.Files.FileExists(Path.Combine(harness.PluginRoot, "hooks", "hooks.json")));
    }

    [Fact]
    public async Task StrictInstallRefusesAForeignTreeAndWritesNothing()
    {
        Harness harness = Harness.Create();
        string foreign = Path.Combine(harness.PluginRoot, "hooks", "hooks.json");
        harness.Files.Seed(foreign, "{ \"owner\": true }");

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(1, exitCode);
        Assert.Contains("refus", output, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("{ \"owner\": true }", harness.Files.ReadAllText(foreign));
        Assert.False(harness.Files.FileExists(harness.ReceiptPath));
    }

    [Fact]
    public async Task PreserveKeepsAForeignTreeAndExitsZero()
    {
        Harness harness = Harness.Create();
        string foreign = Path.Combine(harness.PluginRoot, "hooks", "hooks.json");
        harness.Files.Seed(foreign, "{ \"owner\": true }");

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir,
            preserve: true);

        Assert.Equal(0, exitCode);
        Assert.Contains("kept", output, StringComparison.Ordinal);
        Assert.Equal("{ \"owner\": true }", harness.Files.ReadAllText(foreign));
    }

    [Fact]
    public async Task EditedOwnedTreeIsRefusedUnlessPreserveIsSet()
    {
        Harness harness = Harness.Create();
        _ = await harness.Capture.InstallPluginAsync(CaptureService.FactoryHarness, ifInstalled: false, configDir: null, stateDir: harness.StateDir);
        string hooks = Path.Combine(harness.PluginRoot, "hooks", "hooks.json");
        harness.Files.Seed(hooks, "{ \"owner\": true }");

        (int strictExit, string strictOutput) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);
        Assert.Equal(1, strictExit);
        Assert.Contains("edited", strictOutput, StringComparison.Ordinal);
        Assert.Equal("{ \"owner\": true }", harness.Files.ReadAllText(hooks));

        (int preserveExit, string preserveOutput) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir,
            preserve: true);
        Assert.Equal(0, preserveExit);
        Assert.Contains("kept-edited", preserveOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MalformedReceiptWithNullFilesIsRefusedWithoutThrowing()
    {
        Harness harness = Harness.Create();
        harness.Files.Seed(Path.Combine(harness.PluginRoot, "hooks", "hooks.json"), "{ \"maybe\": true }");
        harness.Files.Seed(harness.ReceiptPath, """{ "Version": 1, "Marketplace": "kyberdash", "Plugin": "kyberdash-factory@kyberdash", "Root": "/x", "Files": null }""");

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(1, exitCode);
        Assert.Contains("foreign", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnreadableReceiptIsRefusedWithoutThrowing()
    {
        Harness harness = Harness.Create();
        _ = await harness.Capture.InstallPluginAsync(CaptureService.FactoryHarness, ifInstalled: false, configDir: null, stateDir: harness.StateDir);
        harness.Files.MakeUnreadable(harness.ReceiptPath);

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(1, exitCode);
        Assert.Contains("unreadable", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FactoryStatusUsesTheHarnessRegistryAsInstallEvidence()
    {
        Harness harness = Harness.Create();
        JsonElement before = HarnessStatus(await harness.Capture.GetCaptureStatusAsync(harness.StateDir), "factory");
        Assert.Equal("off", before.GetProperty("state").GetString());

        _ = await harness.Capture.InstallPluginAsync(CaptureService.FactoryHarness, ifInstalled: false, configDir: null, stateDir: harness.StateDir);

        JsonElement after = HarnessStatus(await harness.Capture.GetCaptureStatusAsync(harness.StateDir), "factory");
        Assert.Equal("on", after.GetProperty("state").GetString());
        Assert.Contains("plugin: installed", after.GetProperty("statusLines")[0].GetString() ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaleStagingDoesNotWeakenAReadyReceiptWhenTheTreeWasEdited()
    {
        Harness harness = Harness.Create();
        _ = await harness.Capture.InstallPluginAsync(CaptureService.FactoryHarness, ifInstalled: false, configDir: null, stateDir: harness.StateDir);
        string hooks = Path.Combine(harness.PluginRoot, "hooks", "hooks.json");
        harness.Files.Seed(hooks, "{ \"owner\": true }");
        harness.Files.Seed(harness.StagingPath, StagingReceipt(harness.MarketplaceRoot));

        (int strictExit, string strictOutput) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);
        Assert.Equal(1, strictExit);
        Assert.Contains("edited", strictOutput, StringComparison.Ordinal);
        Assert.Equal("{ \"owner\": true }", harness.Files.ReadAllText(hooks));

        (int preserveExit, string preserveOutput) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir,
            preserve: true);
        Assert.Equal(0, preserveExit);
        Assert.Contains("kept-edited", preserveOutput, StringComparison.Ordinal);
        Assert.Equal("{ \"owner\": true }", harness.Files.ReadAllText(hooks));
    }

    [Fact]
    public async Task InterruptedWriteDoesNotOverwriteIndependentlyReplacedContent()
    {
        Harness harness = Harness.Create();
        harness.Files.SuccessfulWritesBeforeFailure = 2;

        (int firstExit, _) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);
        Assert.Equal(1, firstExit);
        Assert.True(harness.Files.FileExists(harness.StagingPath));
        harness.Files.SuccessfulWritesBeforeFailure = -1;

        string marketplace = Path.Combine(harness.MarketplaceRoot, ".factory-plugin", "marketplace.json");
        Assert.True(harness.Files.FileExists(marketplace));
        harness.Files.Seed(marketplace, "{ \"owner\": true }");

        (int strictExit, string strictOutput) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);
        Assert.Equal(1, strictExit);
        Assert.Contains("edited", strictOutput, StringComparison.Ordinal);
        Assert.Equal("{ \"owner\": true }", harness.Files.ReadAllText(marketplace));

        (int preserveExit, string preserveOutput) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir,
            preserve: true);
        Assert.Equal(0, preserveExit);
        Assert.Contains("kept-edited", preserveOutput, StringComparison.Ordinal);
        Assert.Equal("{ \"owner\": true }", harness.Files.ReadAllText(marketplace));
    }

    [Fact]
    public async Task StaleStagingAfterSuccessIsIgnoredWhenTheReadyTreeStillMatches()
    {
        Harness harness = Harness.Create();
        _ = await harness.Capture.InstallPluginAsync(CaptureService.FactoryHarness, ifInstalled: false, configDir: null, stateDir: harness.StateDir);
        harness.Files.Seed(harness.StagingPath, StagingReceipt(harness.MarketplaceRoot));
        harness.Cli.Commands.Clear();

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(0, exitCode);
        Assert.Contains("unchanged", output, StringComparison.Ordinal);
        Assert.False(harness.Files.FileExists(harness.StagingPath));
    }

    [Fact]
    public async Task OwnedStaleTreeIsUpgradedToTheCurrentBundle()
    {
        Harness harness = Harness.Create();
        _ = await harness.Capture.InstallPluginAsync(CaptureService.FactoryHarness, ifInstalled: false, configDir: null, stateDir: harness.StateDir);
        string hooks = Path.Combine(harness.PluginRoot, "hooks", "hooks.json");
        string stale = "{ \"stale\": true }";
        harness.Files.Seed(hooks, stale);
        string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(stale)));
        harness.Files.Seed(
            harness.ReceiptPath,
            $$"""
            {
              "Version": 1,
              "Marketplace": "kyberdash",
              "Plugin": "kyberdash-factory@kyberdash",
              "Root": "{{harness.MarketplaceRoot.Replace("\\", "\\\\", StringComparison.Ordinal)}}",
              "Files": [
                { "Path": "kyberdash-factory/hooks/hooks.json", "Sha256": "{{digest}}" }
              ],
              "State": "ready"
            }
            """);
        harness.Cli.Commands.Clear();

        (int exitCode, string output) = await harness.Capture.InstallPluginAsync(
            CaptureService.FactoryHarness,
            ifInstalled: false,
            configDir: null,
            stateDir: harness.StateDir);

        Assert.Equal(0, exitCode);
        Assert.Contains("upgraded", output, StringComparison.Ordinal);
        Assert.Contains("plugin update kyberdash-factory@kyberdash --scope user", harness.Cli.Commands);
        Assert.Equal(FactoryPluginBundle.CurrentFiles()["kyberdash-factory/hooks/hooks.json"], harness.Files.ReadAllText(hooks));
    }

    private static string StagingReceipt(string marketplaceRoot) =>
        $$"""
        {
          "Version": 1,
          "Marketplace": "kyberdash",
          "Plugin": "kyberdash-factory@kyberdash",
          "Root": "{{marketplaceRoot.Replace("\\", "\\\\", StringComparison.Ordinal)}}",
          "Files": [],
          "State": "writing"
        }
        """;

    private static JsonElement HarnessStatus(JsonElement status, string id)
    {
        foreach (JsonElement harness in status.GetProperty("harnesses").EnumerateArray())
        {
            if (harness.GetProperty("id").GetString() == id)
                return harness;
        }

        throw new InvalidOperationException($"Missing harness {id}");
    }

    private sealed class Harness
    {
        public required CaptureService Capture { get; init; }

        public required InMemoryCaptureFileSystem Files { get; init; }

        public required FakeDroidPluginCli Cli { get; init; }

        public required string StateDir { get; init; }

        public string MarketplaceRoot => Path.Combine(StateDir, "marketplaces", "kyberdash");

        public string PluginRoot => Path.Combine(MarketplaceRoot, "kyberdash-factory");

        public string ReceiptPath => Path.Combine(StateDir, "factory-plugin-receipt.json");

        public string StagingPath => Path.Combine(StateDir, "factory-plugin-receipt.writing.json");

        public static Harness Create()
        {
            string root = Path.GetPathRoot(Environment.CurrentDirectory) ?? "/";
            string home = Path.Combine(root, "kw-factory-install-home");
            string stateDir = Path.Combine(home, ".kyberdash");
            InMemoryCaptureFileSystem files = new();
            FakeDroidPluginCli cli = new();
            CaptureService capture = new(
                new FakeSettingsRepository(),
                new InMemoryRelationalStore(),
                new FakeServerStateRepository(),
                new FakeHarnessFileSystem(),
                () => home,
                new ManualTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero)),
                files,
                cli);
            return new Harness
            {
                Capture = capture,
                Files = files,
                Cli = cli,
                StateDir = stateDir,
            };
        }
    }
}
