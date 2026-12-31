using System.Security.Cryptography;
using System.Text;
using KyberWeave.Cli.Commands.Squad;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>
/// T14 RED: <c>squad doctor</c> warns about the retired <c>second-brain</c> skill, whether
/// it survives as an unmanaged directory in a deployed target tree or as a retained entry
/// in a deployment receipt. The warning prints the stale paths, the delete-then-
/// <c>squad update</c> cleanup steps, and the new Kyber-Docs home via <c>docs init</c>.
/// Both facts fail on the phase-1 tree until T15-T17 lands.
/// </summary>
public sealed class SquadDoctorRetiredSkillTests
{
    private readonly InMemorySquadState _state = new();

    /// <summary>
    /// A retired <c>second-brain</c> directory sitting in a deployed target tree without
    /// receipt cover is unmanaged: doctor warns, prints its path, the delete-then-update
    /// steps, and the new Kyber-Docs home. A warning, not a failure: the stale copy works.
    /// </summary>
    [Fact]
    public async Task Doctor_ProjectWorkspaceWithUnmanagedRetiredSkillDir_WarnsWithPathsAndCleanupSteps()
    {
        string workingDir = _state.CreateRoot("doctor-retired-unmanaged");
        string staleDir = Path.Combine(workingDir, ".claude", "skills", "second-brain");
        _state.Files.CreateDirectory(staleDir);
        _state.Files.WriteAllText(
            Path.Combine(staleDir, "SKILL.md"), "---\nname: second-brain\n---\nStale.\n");

        CommandExecution execution = await RunProjectDoctor(workingDir);
        string normalizedOutput = Normalize(execution.Output);

        Assert.Equal(0, execution.ExitCode);
        Assert.Contains("warn", normalizedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("second-brain", normalizedOutput, StringComparison.Ordinal);
        Assert.Contains(Normalize(staleDir), normalizedOutput, StringComparison.Ordinal);
        Assert.Contains("delete", normalizedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("squad update", normalizedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("docs init", normalizedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("kw-docs-", normalizedOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// A deployment receipt that still claims the retired <c>second-brain</c> files is
    /// retained state: doctor warns, prints the stale paths, the delete-then-update steps,
    /// and the new Kyber-Docs home.
    /// </summary>
    [Fact]
    public async Task Doctor_ProjectWorkspaceWithRetainedRetiredReceiptEntry_WarnsAndNamesNewHome()
    {
        string workingDir = _state.CreateRoot("doctor-retired-retained");
        string staleDir = Path.Combine(workingDir, ".claude", "skills", "second-brain");
        _state.Files.CreateDirectory(staleDir);
        byte[] staleBytes = Encoding.UTF8.GetBytes("---\nname: second-brain\n---\nStale.\n");
        _state.Files.WriteAllBytes(Path.Combine(staleDir, "SKILL.md"), staleBytes);
        SeedProjectReceipt(workingDir, ".claude/skills/second-brain/SKILL.md", staleBytes);

        CommandExecution execution = await RunProjectDoctor(workingDir);
        string normalizedOutput = Normalize(execution.Output);

        Assert.Equal(0, execution.ExitCode);
        Assert.Contains("warn", normalizedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("second-brain", normalizedOutput, StringComparison.Ordinal);
        Assert.Contains(Normalize(staleDir), normalizedOutput, StringComparison.Ordinal);
        Assert.Contains("delete", normalizedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("squad update", normalizedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("docs init", normalizedOutput, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("kw-docs-", normalizedOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// A corrupt project receipt is state doctor could not read: it warns naming the
    /// receipt instead of reporting healthy over unread state. A warning, not a
    /// failure: the stale copy works and the registry check below still runs.
    /// </summary>
    [Fact]
    public async Task Doctor_ProjectWorkspaceWithCorruptReceipt_WarnsAboutUnreadableReceipt()
    {
        string workingDir = _state.CreateRoot("doctor-retired-corrupt");
        _state.Files.CreateDirectory(workingDir);
        SquadStateStore stateStore = _state.Store;
        string receiptPath = stateStore.ResolveReceiptPath(workingDir, SquadDeploymentScope.Project);
        _state.Files.CreateDirectory(Path.GetDirectoryName(receiptPath)!);
        _state.Files.WriteAllText(receiptPath, "{ not json");

        CommandExecution execution = await RunProjectDoctor(workingDir);
        string normalizedOutput = Normalize(execution.Output);

        Assert.Equal(0, execution.ExitCode);
        Assert.Contains("receipt", normalizedOutput, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A renamed skill's old folder keeps matching the same requests as its replacement, so doctor
    /// names the new skill.
    /// </summary>
    [Fact]
    public async Task Doctor_ProjectWorkspaceWithRenamedSkillDir_NamesTheNewSkill()
    {
        string workingDir = _state.CreateRoot("doctor-renamed");
        _state.Files.CreateDirectory(Path.Combine(workingDir, ".claude", "skills", "review-council"));

        CommandExecution execution = await RunProjectDoctor(workingDir);
        string normalizedOutput = Normalize(execution.Output);

        Assert.Equal(0, execution.ExitCode);
        Assert.Contains("Retired skill 'review-council'", normalizedOutput, StringComparison.Ordinal);
        Assert.Contains("`kw-review-council`", normalizedOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// Another tool or the user may own a skill called <c>security-review</c>, so a folder alone
    /// is not reported.
    /// </summary>
    [Fact]
    public async Task Doctor_ProjectWorkspaceWithOwnSkillUnderACommonOldName_StaysSilent()
    {
        string workingDir = _state.CreateRoot("doctor-common-own");
        _state.Files.CreateDirectory(Path.Combine(workingDir, ".claude", "skills", "security-review"));

        CommandExecution execution = await RunProjectDoctor(workingDir);

        Assert.Equal(0, execution.ExitCode);
        Assert.DoesNotContain("security-review", Normalize(execution.Output), StringComparison.Ordinal);
    }

    /// <summary>A receipt shows Squad installed the common name, so doctor reports that copy.</summary>
    [Fact]
    public async Task Doctor_ProjectWorkspaceWithReceiptForACommonOldName_Warns()
    {
        string workingDir = _state.CreateRoot("doctor-common-installed");
        byte[] bytes = Encoding.UTF8.GetBytes("---\nname: security-review\n---\nStale.\n");
        SeedProjectReceipt(workingDir, ".claude/skills/security-review/SKILL.md", bytes);

        CommandExecution execution = await RunProjectDoctor(workingDir);
        string normalizedOutput = Normalize(execution.Output);

        Assert.Equal(0, execution.ExitCode);
        Assert.Contains("still claims retired 'security-review'", normalizedOutput, StringComparison.Ordinal);
        Assert.Contains("`kw-security-review`", normalizedOutput, StringComparison.Ordinal);
    }

    /// <summary><c>docs init</c> deploys the Kyber-Docs skills too, so a renamed one's remedy names it.</summary>
    [Fact]
    public async Task Doctor_ProjectWorkspaceWithRenamedDocsSkillDir_NamesDocsInit()
    {
        string workingDir = _state.CreateRoot("doctor-renamed-docs");
        _state.Files.CreateDirectory(Path.Combine(workingDir, ".claude", "skills", "kyber-docs-authoring"));

        CommandExecution execution = await RunProjectDoctor(workingDir);
        string normalizedOutput = Normalize(execution.Output);

        Assert.Equal(0, execution.ExitCode);
        Assert.Contains("`kw-docs-authoring`; `squad update` or `docs init`", normalizedOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every renamed skill names its replacement. A common old name is reported only from a receipt, so a
    /// user's own folder of that name is left alone.
    /// </summary>
    [Theory]
    [InlineData("app-docs-standard", "kw-app-docs-standard", false, false)]
    [InlineData("kyber-docs-authoring", "kw-docs-authoring", false, true)]
    [InlineData("kyber-docs-integrity-review", "kw-docs-integrity-review", false, true)]
    [InlineData("kyber-docs-onboarding-and-assessment", "kw-docs-onboarding", false, true)]
    [InlineData("kyber-weave-cli", "kw-cli", false, false)]
    [InlineData("kyber-weave-model-profile", "kw-model-profile", false, false)]
    [InlineData("review-council", "kw-review-council", false, false)]
    [InlineData("spec-conductor", "kw-spec-conductor", false, false)]
    [InlineData("architecture-decision-record", "kw-architecture-decision-record", true, false)]
    [InlineData("codegraph", "kw-codegraph", true, false)]
    [InlineData("create-pull-request", "kw-create-pull-request", true, false)]
    [InlineData("security-review", "kw-security-review", true, false)]
    [InlineData("setup-dev-environment", "kw-setup-dev-environment", true, false)]
    public void ARenamedSkillNamesItsReplacement(
        string oldName,
        string newName,
        bool onlyWhenInstalled,
        bool docsInitDeploysIt)
    {
        SquadRetiredSkill skill = Assert.IsType<SquadRetiredSkill>(SquadRetiredSkills.Find(oldName));

        string commands = docsInitDeploysIt ? "`squad update` or `docs init`" : "`squad update`";
        Assert.Equal($"It was renamed `{newName}`; {commands} deploys that skill.", skill.NewHome);
        Assert.Equal(onlyWhenInstalled, skill.OnlyWhenInstalled);
    }

    private async Task<CommandExecution> RunProjectDoctor(string workingDir)
    {
        FakeProcessExecutor executor = new FakeProcessExecutor()
            .WithProbeOutput("kyber-weave-mcp", "kyber-weave-mcp 1.2.3\n");
        SquadDoctorCommand command = SquadTestCommands.InMemoryDoctor(
            _state,
            executor,
            workingDirectory: workingDir);

        return await Capture(() => command.ExecuteAsync(
            null!,
            new SquadDoctorSettings
            {
                Path = workingDir,
                Global = false
            },
            CancellationToken.None));
    }

    private void SeedProjectReceipt(string targetRoot, string relativePath, byte[] content)
    {
        SquadStateStore stateStore = _state.Store;
        string receiptPath = stateStore.ResolveReceiptPath(targetRoot, SquadDeploymentScope.Project);
        string lockPath = stateStore.ResolveLockPath(targetRoot, SquadDeploymentScope.Project);
        _state.Files.CreateDirectory(Path.GetDirectoryName(receiptPath)!);

        string sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        SquadReceipt receipt = new SquadReceipt(
            Schema: "kyber-squad.receipt/v1",
            Scope: SquadDeploymentScope.Project,
            TargetRoot: ".",
            InstalledAtUtc: DateTimeOffset.UtcNow,
            Degradations: [],
            Files: [new SquadOwnedFile(relativePath, sha256, "claude", Adopted: false)]);
        SquadLock squadLock = new SquadLock(
            Schema: "kyber-squad.lock/v1",
            SquadVersion: "1.2.3",
            CliVersion: "1.2.3",
            McpVersion: "1.2.3",
            Bundle: "full",
            Targets: ["claude"],
            Exclusions: [],
            Translation: "best-effort",
            BundleDigest: "a".PadRight(64, '0'),
            AssetDigest: "b".PadRight(64, '0'),
            Apm: SquadApmIdentity.None);

        _state.Files.WriteAllText(receiptPath, stateStore.SerializeReceipt(receipt));
        _state.Files.WriteAllText(lockPath, stateStore.SerializeLock(squadLock));
    }

    private static async Task<CommandExecution> Capture(Func<Task<int>> execute)
    {
        CapturedConsoleExecution<int> execution = await ProcessConsoleCapture.RunAsync(execute);
        return new CommandExecution(execution.Result, execution.Output);
    }

    private static string Normalize(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private sealed record CommandExecution(int ExitCode, string Output);
}
