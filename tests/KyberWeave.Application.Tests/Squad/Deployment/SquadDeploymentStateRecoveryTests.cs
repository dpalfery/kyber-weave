using System.Text.Json.Nodes;
using KyberWeave.Core.Squad.Deployment;
using KyberWeave.Testing.Squad;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Application.Tests.Squad.Deployment;

/// <summary>
/// Deployment-state contracts: claim and authority recovery. Split from the one class that used to hold all of
/// them, so xUnit runs the themes on different cores.
/// </summary>
public sealed class SquadDeploymentStateRecoveryTests : InMemoryDeploymentStateTestBase
{
    [Fact]
    public async Task UninstallRecoversAnInterruptedUpdateFirstThenUninstallsInTheSameRun()
    {
        TransactionFixture fixture = TransactionFixture.Create(this);
        SortedDictionary<string, TreeEntry> interrupted = InterruptTransactionAfter(
            fixture,
            SquadTransactionStepKind.FileBackedUp);
        RestoreTree(fixture.Path, interrupted);
        string journal = Path.Combine(fixture.Path, ".kyber-weave", ".squad-transaction", "intent.json");
        Assert.True(Files.FileExists(journal));
        SquadLifecycleService lifecycle = LifecycleAt(fixture.Path);

        SquadLifecycleResult result = await lifecycle.UninstallAsync(
            new SquadUninstallRequest(fixture.Path, SquadDeploymentScope.Project),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.False(Files.FileExists(journal));
        Assert.False(Files.FileExists(ToPlatformPath(fixture.Path, fixture.RelativePath)));
        Assert.Contains(
            result.Warnings!,
            warning => warning.StartsWith("Recovered an unfinished Squad transaction", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UninstallRefusesWhenTheInterruptedTransactionCannotBeRecoveredAndChangesNothing()
    {
        TransactionFixture fixture = TransactionFixture.Create(this);
        SortedDictionary<string, TreeEntry> interrupted = InterruptTransactionAfter(
            fixture,
            SquadTransactionStepKind.FileBackedUp);
        RestoreTree(fixture.Path, interrupted);
        string journal = Path.Combine(fixture.Path, ".kyber-weave", ".squad-transaction", "intent.json");
        string document = Files.ReadAllText(journal);
        Files.WriteAllText(journal, CorruptJournalDocument(document, "unknown"));
        SortedDictionary<string, TreeEntry> before = CaptureTree(fixture.Path);
        SquadLifecycleService lifecycle = LifecycleAt(fixture.Path);

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            lifecycle.UninstallAsync(
                new SquadUninstallRequest(fixture.Path, SquadDeploymentScope.Project),
                TestContext.Current.CancellationToken));

        Assert.Contains("could not be recovered", refused.Message, StringComparison.Ordinal);
        Assert.Contains(".squad-transaction", refused.Message, StringComparison.Ordinal);
        Assert.IsType<InvalidDataException>(refused.InnerException);
        AssertTreesEqual(before, CaptureTree(fixture.Path));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    [InlineData("missing")]
    [InlineData("null")]
    public void RecoverInvalidPreparedJournalIsNonAuthoritative(string corruption)
    {
        TransactionFixture fixture = TransactionFixture.Create(this);
        string fixturePath = fixture.Path;
        SortedDictionary<string, TreeEntry> interrupted = InterruptTransactionAfter(
            fixture,
            SquadTransactionStepKind.FileBackedUp);
        RestoreTree(fixturePath, interrupted);
        string intentPath = Path.Combine(
            fixturePath,
            ".kyber-weave",
            ".squad-transaction",
            "intent.json");
        string journal = Files.ReadAllText(intentPath);
        Files.WriteAllText(
            intentPath,
            CorruptJournalDocument(journal, corruption));
        SortedDictionary<string, TreeEntry> beforeRecovery = CaptureTree(fixturePath);
        SquadTransaction transaction = TransactionAt(fixturePath);

        Exception? exception = Record.Exception(() => transaction.Recover(
            fixturePath,
            SquadDeploymentScope.Project));

        InvalidDataException invalid = Assert.IsType<InvalidDataException>(exception);
        Assert.Contains("Squad", invalid.Message, StringComparison.OrdinalIgnoreCase);
        AssertTreesEqual(beforeRecovery, CaptureTree(fixturePath));
    }

    [Theory]
    [InlineData("missing-write", "file")]
    [InlineData("missing-write", "directory")]
    [InlineData("missing-write", "link")]
    [InlineData("existing-write", "file")]
    [InlineData("existing-write", "directory")]
    [InlineData("existing-write", "link")]
    [InlineData("existing-delete", "file")]
    [InlineData("existing-delete", "directory")]
    [InlineData("existing-delete", "link")]
    public void LeafClaimChangedPreconditionIsNeverOverwrittenOrDeleted(
        string operation,
        string racedNodeKind)
    {
        DeploymentScope fixture = NewScope();
        string fixturePath = fixture.Path;
        const string relativePath = ".codex/agents/conductor.toml";
        SquadDeploymentPlan plan;
        if (operation == "missing-write")
        {
            plan = Planner.CreateInstall(
                fixturePath,
                SquadDeploymentScope.Project,
                Lock(),
                [Rendered(relativePath, "generated")],
                [],
                false,
                new FixedTimeProvider(InstalledAt));
        }
        else
        {
            Write(fixturePath, relativePath, "installed");
            SquadReceipt receipt = Receipt(new SquadOwnedFile(
                relativePath,
                Digest("installed"),
                "codex",
                false));
            WriteState(fixturePath, Lock(), receipt);
            plan = operation == "existing-write"
                ? Planner.CreateUpdate(
                    fixturePath,
                    SquadDeploymentScope.Project,
                    Lock("1.2.4"),
                    [Rendered(relativePath, "updated")],
                    receipt,
                    [],
                    false,
                    new FixedTimeProvider(InstalledAt.AddDays(1)))
                : Planner.CreateUninstall(
                    fixturePath,
                    SquadDeploymentScope.Project,
                    receipt);
        }

        LeafRaceObserver observer = new(Files, fixturePath, relativePath, racedNodeKind);
        SquadTransaction transaction = TransactionAt(fixturePath, observer);

        Exception? exception = Record.Exception(() => transaction.Execute(plan));

        InvalidOperationException conflict = Assert.IsAssignableFrom<InvalidOperationException>(exception);
        Assert.Contains(Path.GetFileName(relativePath), conflict.Message, StringComparison.Ordinal);
        AssertTreeEntryEqual(
            Assert.IsType<TreeEntry>(observer.RacedEntry),
            CaptureTree(fixturePath)[relativePath]);
        Assert.True(Files.FileExists(observer.ExternalCanaryPath));
        Assert.True(Files.DirectoryExists(Path.Combine(
            fixturePath,
            ".kyber-weave",
            ".squad-transaction")));
    }

    [Theory]
    [InlineData("missing-required")]
    [InlineData("undeclared-file")]
    [InlineData("undeclared-link")]
    [InlineData("undeclared-directory")]
    [InlineData("duplicate-identity")]
    [InlineData("swapped-area")]
    [InlineData("swapped-role")]
    [InlineData("swapped-lifecycle")]
    [InlineData("invalid-transition")]
    [InlineData("well-digested-unexpected")]
    public void RecoverPreparedArtifactAuthorityMustExactlyDescribeTransactionTree(
        string corruption)
    {
        TransactionFixture fixture = TransactionFixture.Create(this);
        string fixturePath = fixture.Path;
        SortedDictionary<string, TreeEntry> interrupted = InterruptTransactionAfterCheckpoint(
            fixture,
            SquadTransactionCheckpointKind.Prepared);
        RestoreTree(fixturePath, interrupted);
        string transactionDirectory = Path.Combine(
            fixturePath,
            ".kyber-weave",
            ".squad-transaction");
        string intentPath = Path.Combine(transactionDirectory, "intent.json");
        JsonObject intent = ReadJsonObject(intentPath);
        JsonArray artifacts = Assert.IsType<JsonArray>(intent["artifacts"]);
        Assert.NotEmpty(artifacts);
        AssertPreparedArtifactAuthority(artifacts);
        CorruptPreparedAuthority(intent, transactionDirectory, corruption);
        WriteJsonObject(intentPath, intent);
        SortedDictionary<string, TreeEntry> beforeRecovery = CaptureTree(fixturePath);
        SquadTransaction transaction = TransactionAt(fixturePath);

        Exception? exception = Record.Exception(() => transaction.Recover(
            fixturePath,
            SquadDeploymentScope.Project));

        InvalidDataException invalid = Assert.IsType<InvalidDataException>(exception);
        Assert.Contains("Squad", invalid.Message, StringComparison.OrdinalIgnoreCase);
        AssertTreesEqual(beforeRecovery, CaptureTree(fixturePath));
    }

    [Fact]
    public void RecoverToleratesAnEmptyUndescribedFolderInTheTransactionTree()
    {
        TransactionFixture fixture = TransactionFixture.Create(this);
        string fixturePath = fixture.Path;
        SortedDictionary<string, TreeEntry> interrupted = InterruptTransactionAfterCheckpoint(
            fixture,
            SquadTransactionCheckpointKind.Prepared);
        RestoreTree(fixturePath, interrupted);
        string transactionDirectory = Path.Combine(fixturePath, ".kyber-weave", ".squad-transaction");

        // What a kill between a stage move and the removal of its now-empty folders leaves.
        Files.CreateDirectory(Path.Combine(transactionDirectory, "staging", "emptied-by-a-kill"));

        Exception? exception = Record.Exception(() => TransactionAt(fixturePath).Recover(
            fixturePath,
            SquadDeploymentScope.Project));

        Assert.Null(exception);
        Assert.False(Files.DirectoryExists(transactionDirectory));
    }

    [Fact]
    public void RecoverValidCreatedDirectoryAuthorityRemovesOnlyDeclaredEmptyDirectoriesDeepestFirst()
    {
        DeploymentScope fixture = NewScope();
        string targetRoot = Path.Combine(fixture.Path, "target");
        string applicationData = Path.Combine(fixture.Path, "application-data");
        Files.CreateDirectory(targetRoot);
        Write(fixture.Path, "beside-target/canary.txt", "sibling canary");
        Write(applicationData, "shared/canary.txt", "application canary");
        SortedDictionary<string, TreeEntry> before = CaptureTree(fixture.Path);
        SquadStateStore store = StoreAt(applicationData);
        CheckpointFailingObserver observer = new(
            Files,
            fixture.Path,
            SquadTransactionCheckpointKind.Prepared);
        Assert.Throws<InjectedSquadTransactionFailure>(() =>
            TransactionAt(applicationData, observer).Execute(CreateGlobalInstallPlan(targetRoot)));
        RestoreTree(
            fixture.Path,
            Assert.IsType<SortedDictionary<string, TreeEntry>>(
                observer.InterruptedTreeSnapshot));
        string intentPath = Path.Combine(
            store.ResolveTransactionDirectory(targetRoot, SquadDeploymentScope.Global),
            "intent.json");
        JsonObject intent = ReadJsonObject(intentPath);
        Assert.False(intent.ContainsKey("missingJournalDirectoryCount"));
        JsonArray createdDirectories = Assert.IsType<JsonArray>(intent["createdDirectories"]);
        AssertCreatedDirectoryAuthorityIsCanonical(createdDirectories);

        TransactionAt(applicationData).Recover(targetRoot, SquadDeploymentScope.Global);

        AssertTreesEqual(before, CaptureTree(fixture.Path));
    }

    [Theory]
    [InlineData("file-write", "ActiveTransitionWritten")]
    [InlineData("file-write", "OriginalClaimed")]
    [InlineData("file-write", "AfterImagePublished")]
    [InlineData("link-write", "ActiveTransitionWritten")]
    [InlineData("link-write", "OriginalClaimed")]
    [InlineData("link-write", "AfterImagePublished")]
    [InlineData("file-delete", "ActiveTransitionWritten")]
    [InlineData("file-delete", "OriginalClaimed")]
    [InlineData("file-delete", "AfterImagePublished")]
    [InlineData("link-delete", "ActiveTransitionWritten")]
    [InlineData("link-delete", "OriginalClaimed")]
    [InlineData("link-delete", "AfterImagePublished")]
    [InlineData("lock-write", "ActiveTransitionWritten")]
    [InlineData("lock-write", "OriginalClaimed")]
    [InlineData("lock-write", "AfterImagePublished")]
    [InlineData("lock-delete", "ActiveTransitionWritten")]
    [InlineData("lock-delete", "OriginalClaimed")]
    [InlineData("lock-delete", "AfterImagePublished")]
    [InlineData("receipt-write", "ActiveTransitionWritten")]
    [InlineData("receipt-write", "OriginalClaimed")]
    [InlineData("receipt-write", "AfterImagePublished")]
    [InlineData("receipt-delete", "ActiveTransitionWritten")]
    [InlineData("receipt-delete", "OriginalClaimed")]
    [InlineData("receipt-delete", "AfterImagePublished")]
    public void RecoverActiveClaimTransitionRestoresOriginalWithoutConflict(
        string scenario,
        string crashPoint)
    {
        Assert.True(
            Enum.TryParse(crashPoint, out SquadTransactionCheckpointKind checkpoint),
            $"K4q requires the opt-in '{crashPoint}' crash boundary.");
        DeploymentScope fixture = NewScope();
        ActiveTransitionScenario recoveryScenario = CreateActiveTransitionScenario(
            fixture.Path,
            scenario);
        SortedDictionary<string, TreeEntry> before = CaptureTree(fixture.Path);
        ActiveTransitionCrashObserver observer = new(
            Files,
            fixture.Path,
            checkpoint,
            recoveryScenario.Subject);
        SquadTransaction transaction = TransactionAt(fixture.Path, observer);

        Assert.Throws<InjectedSquadTransactionFailure>(() =>
            transaction.Execute(recoveryScenario.Plan));
        RestoreTree(
            fixture.Path,
            Assert.IsType<SortedDictionary<string, TreeEntry>>(
                observer.InterruptedTreeSnapshot));

        transaction.Recover(fixture.Path, SquadDeploymentScope.Project);
        SortedDictionary<string, TreeEntry> afterFirstRecovery = CaptureTree(fixture.Path);
        transaction.Recover(fixture.Path, SquadDeploymentScope.Project);

        AssertTreesEqual(before, afterFirstRecovery);
        AssertTreesEqual(afterFirstRecovery, CaptureTree(fixture.Path));
    }

    /// <summary>
    ///     A recovery that is interrupted after it moved a claimed original back leaves the journal naming a claim
    ///     that is gone. The next recovery must finish the rollback instead of refusing the journal for good.
    /// </summary>
    [Theory]
    [InlineData("file-delete")]
    [InlineData("link-delete")]
    [InlineData("lock-delete")]
    [InlineData("receipt-delete")]
    public void RecoverFinishesAfterAnEarlierRecoveryMovedTheClaimedOriginalBack(string scenario)
    {
        string root = NewScope().Path;
        SortedDictionary<string, TreeEntry> before =
            InterruptADeletion(root, scenario, out string claim, out string target);
        Files.MoveFile(claim, target);

        TransactionAt(root).Recover(root, SquadDeploymentScope.Project);

        AssertTreesEqual(before, CaptureTree(root));
    }

    /// <summary>A claim that is gone without its original back in place is a damaged journal: nothing is changed.</summary>
    [Theory]
    [InlineData("file-delete", null)]
    [InlineData("file-delete", "someone else's edit")]
    [InlineData("link-delete", null)]
    [InlineData("link-delete", "someone else's edit")]
    [InlineData("lock-delete", null)]
    [InlineData("lock-delete", "someone else's edit")]
    [InlineData("receipt-delete", null)]
    [InlineData("receipt-delete", "someone else's edit")]
    public void RecoverRefusesAMissingClaimWhoseOriginalIsNotBack(string scenario, string? liveContent)
    {
        string root = NewScope().Path;
        _ = InterruptADeletion(root, scenario, out string claim, out string target);
        Files.DeleteFile(claim);
        if (liveContent is not null)
            Files.WriteAllText(target, liveContent);
        SortedDictionary<string, TreeEntry> damaged = CaptureTree(root);

        InvalidDataException refusal = Assert.Throws<InvalidDataException>(() =>
            TransactionAt(root).Recover(root, SquadDeploymentScope.Project));

        Assert.Contains(target, refusal.Message, StringComparison.Ordinal);
        AssertTreesEqual(damaged, CaptureTree(root));
    }

    /// <summary>
    ///     An edit made after the backup is claimed with the entry, so the claim is its only copy. When the live path
    ///     holds the original again by then, the rollback and every recovery must keep that copy and say where it is.
    /// </summary>
    [Theory]
    [InlineData("target", "file")]
    [InlineData("target", "file-link")]
    [InlineData("lock", "file")]
    [InlineData("lock", "directory-link")]
    [InlineData("receipt", "file")]
    public void AClaimThatHoldsTheOnlyCopyOfAnEditIsKeptAndNamed(string subject, string kind)
    {
        string root = NewScope().Path;
        ClaimMutationScenario scenario = CreateClaimMutationScenario(root, subject, kind);
        SortedDictionary<string, TreeEntry> before = CaptureTree(root);
        string target = ToPlatformPath(root, scenario.LiveRelativePath);
        TreeEntry original = before[scenario.LiveRelativePath];
        CheckpointObserver observer = new(checkpoint =>
        {
            if (checkpoint.Kind == SquadTransactionCheckpointKind.Prepared)
                Edit(target, original);
            else if (checkpoint.Kind == SquadTransactionCheckpointKind.OriginalClaimed &&
                     checkpoint.RelativePath == scenario.Subject)
                Put(target, original);
        });

        SquadDeploymentConflictException failure = Assert.ThrowsAny<SquadDeploymentConflictException>(() =>
            TransactionAt(root, observer).Execute(scenario.Plan));

        Assert.Contains($"'{target}' (kept at", failure.Message, StringComparison.Ordinal);
        AssertRecoveryKeepsAndNamesTheEditOf(root, before, target);
    }

    /// <summary>A link respelled as an absolute path is an edit, although it leads to the same directory.</summary>
    [Fact]
    public void ADirectoryLinkRespelledAsAnAbsolutePathIsKeptAndNamed()
    {
        string root = NewScope().Path;
        ClaimMutationScenario scenario = CreateClaimMutationScenario(root, "lock", "directory-link");
        SortedDictionary<string, TreeEntry> before = CaptureTree(root);
        string target = ToPlatformPath(root, scenario.LiveRelativePath);
        TreeEntry original = before[scenario.LiveRelativePath];
        string absolute = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(target)!, original.LinkTarget!));
        CheckpointObserver observer = new(checkpoint =>
        {
            if (checkpoint.Kind == SquadTransactionCheckpointKind.Prepared)
                Put(target, original with { LinkTarget = absolute });
            else if (checkpoint.Kind == SquadTransactionCheckpointKind.OriginalClaimed &&
                     checkpoint.RelativePath == scenario.Subject)
                Put(target, original);
        });

        Assert.ThrowsAny<Exception>(() => TransactionAt(root, observer).Execute(scenario.Plan));

        AssertRecoveryKeepsAndNamesTheEditOf(root, before, target);
    }

    /// <summary>
    ///     A file that lands in a folder just before the folder is claimed is kept and named, even when something
    ///     else has put an empty folder back at the path by then.
    /// </summary>
    [Fact]
    public void AFileInAClaimedFolderIsKeptWhenAnEmptyFolderTakesItsPlace()
    {
        string root = NewScope().Path;
        ClaimMutationScenario scenario = CreateClaimMutationScenario(root, "lock", "directory");
        string target = ToPlatformPath(root, scenario.LiveRelativePath);
        CheckpointObserver observer = new(checkpoint =>
        {
            if (checkpoint.Kind == SquadTransactionCheckpointKind.Prepared)
                Files.WriteAllText(Path.Combine(target, "notes.txt"), "the user's notes");
            else if (checkpoint.Kind == SquadTransactionCheckpointKind.OriginalClaimed &&
                     checkpoint.RelativePath == scenario.Subject)
                Files.CreateDirectory(target);
        });

        SquadDeploymentConflictException failure = Assert.ThrowsAny<SquadDeploymentConflictException>(() =>
            TransactionAt(root, observer).Execute(scenario.Plan));

        Assert.Contains($"'{target}' (kept at", failure.Message, StringComparison.Ordinal);
        string notes = Assert.Single(CaptureTree(root).Keys, path => path.EndsWith("/notes.txt", StringComparison.Ordinal));
        Assert.Equal("the user's notes", Files.ReadAllText(ToPlatformPath(root, notes)));
    }

    /// <summary>Deleting the folder as told must not lose a second edit, so the message names every kept copy.</summary>
    [Fact]
    public void EveryKeptEditIsNamed()
    {
        string root = NewScope().Path;
        ClaimMutationScenario scenario = CreateClaimMutationScenario(root, "receipt", "file");
        SortedDictionary<string, TreeEntry> before = CaptureTree(root);
        string receipt = ToPlatformPath(root, scenario.LiveRelativePath);
        string stateLock = StoreAt(root).ResolveLockPath(root, SquadDeploymentScope.Project);
        CheckpointObserver observer = new(checkpoint =>
        {
            if (checkpoint.Kind == SquadTransactionCheckpointKind.Prepared)
            {
                Files.WriteAllText(receipt, "an edited receipt");
                Files.WriteAllText(stateLock, "an edited lock");
            }
            else if (checkpoint.Kind == SquadTransactionCheckpointKind.OriginalClaimed &&
                     checkpoint.RelativePath == scenario.Subject)
            {
                Put(receipt, before[scenario.LiveRelativePath]);
            }
        });

        SquadDeploymentConflictException failure = Assert.ThrowsAny<SquadDeploymentConflictException>(() =>
            TransactionAt(root, observer).Execute(scenario.Plan));

        Assert.Contains($"'{receipt}' (kept at", failure.Message, StringComparison.Ordinal);
        AssertRecoveryKeepsAndNamesTheEditOf(root, before, receipt, stateLock);
    }

    /// <summary>
    ///     A directory is backed up as an empty one and fingerprinted as a directory only, so what it holds exists
    ///     nowhere else: it is never taken into the transaction folder, which is deleted once the run is over.
    /// </summary>
    [Theory]
    [InlineData("lock")]
    [InlineData("receipt")]
    public void ADirectoryHoldingFilesIsNeverTakenIntoTheTransaction(string subject)
    {
        string root = NewScope().Path;
        ClaimMutationScenario scenario = CreateClaimMutationScenario(root, subject, "directory");
        string child = Path.Combine(ToPlatformPath(root, scenario.LiveRelativePath), "child.txt");
        Files.WriteAllText(child, "a file only the directory holds");

        Exception? failure = Record.Exception(() => TransactionAt(root).Execute(scenario.Plan));

        Assert.Equal("a file only the directory holds", Files.ReadAllText(child));
        InvalidOperationException conflict = Assert.IsAssignableFrom<InvalidOperationException>(failure);
        Assert.Contains("changed", conflict.Message, StringComparison.Ordinal);
    }

    /// <summary>A file put into a claimed directory is an edit, so a rollback keeps and names it.</summary>
    [Theory]
    [InlineData("lock")]
    [InlineData("receipt")]
    public void AFilePutIntoAClaimedDirectoryIsKeptAndNamed(string subject)
    {
        string root = NewScope().Path;
        ClaimMutationScenario scenario = CreateClaimMutationScenario(root, subject, "directory");
        string live = ToPlatformPath(root, scenario.LiveRelativePath);
        string child = string.Empty;
        CheckpointObserver observer = new(checkpoint =>
        {
            if (checkpoint.Kind != SquadTransactionCheckpointKind.AfterImagePublished ||
                checkpoint.RelativePath != scenario.Subject)
                return;

            // A receipt is claimed after the lock, so the directory is what tells this claim from the other.
            string claim = Assert.Single(
                CaptureTree(root),
                pair => IsClaim(pair.Key) && pair.Value.Kind == TreeEntryKind.Directory).Key;
            child = Path.Combine(ToPlatformPath(root, claim), "child.tmp");
            Files.WriteAllText(child, "written after the claim");
            throw new InjectedSquadTransactionFailure();
        });

        SquadDeploymentConflictException failure = Assert.ThrowsAny<SquadDeploymentConflictException>(() =>
            TransactionAt(root, observer).Execute(scenario.Plan));

        Assert.Contains($"'{live}' (kept at", failure.Message, StringComparison.Ordinal);
        SquadDeploymentConflictException refusal = Assert.ThrowsAny<SquadDeploymentConflictException>(() =>
            TransactionAt(root).Recover(root, SquadDeploymentScope.Project));
        Assert.Contains($"'{live}' (kept at", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("written after the claim", Files.ReadAllText(child));
    }

    /// <summary>
    ///     The same holds when the deployment was deleting the directory, so nothing is at its path when the rollback
    ///     runs: the claim stays, and the path gets an empty directory back.
    /// </summary>
    [Theory]
    [InlineData("lock")]
    [InlineData("receipt")]
    public void AFilePutIntoADirectoryClaimedForDeletionIsKeptAndNamed(string subject)
    {
        string root = NewScope().Path;
        WriteState(root, Lock(), Receipt());
        SquadStateStore store = StoreAt(root);
        string live = subject == "lock"
            ? store.ResolveLockPath(root, SquadDeploymentScope.Project)
            : store.ResolveReceiptPath(root, SquadDeploymentScope.Project);
        ConfigureOriginalNode(root, live, subject, "directory");
        SquadDeploymentPlan plan = Planner.CreateUninstall(root, SquadDeploymentScope.Project, Receipt());
        string child = string.Empty;
        CheckpointObserver observer = new(checkpoint =>
        {
            if (checkpoint.Kind != SquadTransactionCheckpointKind.AfterImagePublished ||
                checkpoint.RelativePath != subject)
                return;

            string claim = Assert.Single(
                CaptureTree(root),
                pair => IsClaim(pair.Key) && pair.Value.Kind == TreeEntryKind.Directory).Key;
            child = Path.Combine(ToPlatformPath(root, claim), "child.txt");
            Files.WriteAllText(child, "written after the claim");
            throw new InjectedSquadTransactionFailure();
        });

        SquadDeploymentConflictException failure = Assert.ThrowsAny<SquadDeploymentConflictException>(() =>
            TransactionAt(root, observer).Execute(plan));

        Assert.Contains($"'{live}' (kept at", failure.Message, StringComparison.Ordinal);
        SquadDeploymentConflictException refusal = Assert.ThrowsAny<SquadDeploymentConflictException>(() =>
            TransactionAt(root).Recover(root, SquadDeploymentScope.Project));
        Assert.Contains($"'{live}' (kept at", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("written after the claim", Files.ReadAllText(child));
        Assert.True(Files.DirectoryExists(live));
    }

    /// <summary>
    ///     A program that had a file open can write to it after the claim, before or after the new version is
    ///     published. The rollback and every later recovery restore the original, and keep and name the edit.
    /// </summary>
    [Theory]
    [InlineData("target", SquadTransactionCheckpointKind.OriginalClaimed)]
    [InlineData("target", SquadTransactionCheckpointKind.AfterImagePublished)]
    [InlineData("lock", SquadTransactionCheckpointKind.OriginalClaimed)]
    [InlineData("lock", SquadTransactionCheckpointKind.AfterImagePublished)]
    [InlineData("receipt", SquadTransactionCheckpointKind.OriginalClaimed)]
    [InlineData("receipt", SquadTransactionCheckpointKind.AfterImagePublished)]
    public void AnEditMadeToAClaimedFileIsKeptAndNamed(string subject, SquadTransactionCheckpointKind editedAt)
    {
        string root = NewScope().Path;
        ClaimMutationScenario scenario = CreateClaimMutationScenario(root, subject, "file");
        SortedDictionary<string, TreeEntry> before = CaptureTree(root);
        string target = ToPlatformPath(root, scenario.LiveRelativePath);
        HashSet<string> earlier = [];
        CheckpointObserver observer = new(checkpoint =>
        {
            string[] claims = [.. CaptureTree(root).Keys.Where(IsClaim)];
            if (checkpoint.RelativePath == scenario.Subject &&
                checkpoint.Kind == SquadTransactionCheckpointKind.ActiveTransitionWritten)
                earlier.UnionWith(claims);
            if (checkpoint.RelativePath != scenario.Subject || checkpoint.Kind != editedAt)
                return;

            string claim = Assert.Single(claims, path => !earlier.Contains(path));
            Files.WriteAllText(ToPlatformPath(root, claim), "written through an open handle");
            throw new InjectedSquadTransactionFailure();
        });

        SquadDeploymentConflictException failure = Assert.ThrowsAny<SquadDeploymentConflictException>(() =>
            TransactionAt(root, observer).Execute(scenario.Plan));

        Assert.Contains($"'{target}' (kept at", failure.Message, StringComparison.Ordinal);
        AssertRecoveryKeepsAndNamesTheEditOf(root, before, target);
    }

    /// <summary>The same edit is kept when the run was killed, so that recovery is the first to see it.</summary>
    [Theory]
    [InlineData("file-delete")]
    [InlineData("lock-delete")]
    [InlineData("receipt-delete")]
    public void RecoverKeepsAndNamesAnEditMadeToAClaimedFile(string scenario)
    {
        string root = NewScope().Path;
        SortedDictionary<string, TreeEntry> before =
            InterruptADeletion(root, scenario, out string claim, out string target);
        Files.WriteAllText(claim, "written through an open handle");

        AssertRecoveryKeepsAndNamesTheEditOf(root, before, target);
    }

    /// <summary>
    ///     Claiming rewrites a relative directory link to resolve from the transaction folder. That is not an edit, so
    ///     recovery must still finish.
    /// </summary>
    [Fact]
    public void RecoverFinishesWhileItHoldsARelativeDirectoryLink()
    {
        string root = NewScope().Path;
        ClaimMutationScenario scenario = CreateClaimMutationScenario(root, "lock", "directory-link");
        SortedDictionary<string, TreeEntry> before = CaptureTree(root);
        ActiveTransitionCrashObserver observer = new(
            Files,
            root,
            SquadTransactionCheckpointKind.AfterImagePublished,
            scenario.Subject);
        Assert.ThrowsAny<Exception>(() => TransactionAt(root, observer).Execute(scenario.Plan));
        SortedDictionary<string, TreeEntry> interrupted =
            Assert.IsType<SortedDictionary<string, TreeEntry>>(observer.InterruptedTreeSnapshot);
        RestoreTree(root, interrupted);
        Assert.Contains(interrupted, pair =>
            IsClaim(pair.Key) && pair.Value.Kind == TreeEntryKind.DirectorySymbolicLink);

        TransactionAt(root).Recover(root, SquadDeploymentScope.Project);

        AssertTreesEqual(before, CaptureTree(root));
    }

    private void AssertRecoveryKeepsAndNamesTheEditOf(
        string root,
        SortedDictionary<string, TreeEntry> before,
        params string[] targets)
    {
        string folder = StoreAt(root).ResolveTransactionDirectory(root, SquadDeploymentScope.Project);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            SquadDeploymentConflictException refusal = Assert.ThrowsAny<SquadDeploymentConflictException>(() =>
                TransactionAt(root).Recover(root, SquadDeploymentScope.Project));

            SortedDictionary<string, TreeEntry> after = CaptureTree(root);
            foreach (string target in targets)
            {
                string relative = Path.GetRelativePath(root, target).Replace(Path.DirectorySeparatorChar, '/');
                AssertTreeEntryEqual(before[relative], after[relative]);
                string claim = Assert.Single(
                    after.Keys,
                    path => IsClaim(path) && refusal.Message.Contains(
                        $"'{target}' (kept at '{ToPlatformPath(root, path)}')",
                        StringComparison.Ordinal));
                Assert.False(
                    after[claim].LinkTarget == before[relative].LinkTarget &&
                    (after[claim].Content ?? []).SequenceEqual(before[relative].Content ?? []),
                    "The kept copy must hold the edit, not the original.");
            }

            Assert.EndsWith($"then delete '{folder}'.", refusal.Message, StringComparison.Ordinal);
        }
    }

    private void Edit(string path, TreeEntry original)
    {
        string elsewhere = Path.Combine(Path.GetDirectoryName(path)!, "edited-elsewhere");
        if (original.Kind == TreeEntryKind.DirectorySymbolicLink)
            Files.CreateDirectory(elsewhere);
        Put(path, original.LinkTarget is null
            ? original with { Content = "an edit made during the update"u8.ToArray() }
            : original with { LinkTarget = "edited-elsewhere" });
    }

    private void Put(string path, TreeEntry entry)
    {
        DeleteLeafEntry(path);
        if (entry.Kind == TreeEntryKind.DirectorySymbolicLink)
            Files.CreateDirectoryLink(path, entry.LinkTarget!);
        else if (entry.LinkTarget is not null)
            Files.CreateFileLink(path, entry.LinkTarget);
        else
            Files.WriteAllBytes(path, entry.Content!);
    }

    private SortedDictionary<string, TreeEntry> InterruptADeletion(
        string root,
        string scenarioName,
        out string claim,
        out string target)
    {
        ActiveTransitionScenario scenario = CreateActiveTransitionScenario(root, scenarioName);
        SortedDictionary<string, TreeEntry> before = CaptureTree(root);
        ActiveTransitionCrashObserver observer = new(
            Files,
            root,
            SquadTransactionCheckpointKind.AfterImagePublished,
            scenario.Subject);
        Assert.Throws<InjectedSquadTransactionFailure>(() => TransactionAt(root, observer).Execute(scenario.Plan));
        SortedDictionary<string, TreeEntry> interrupted =
            Assert.IsType<SortedDictionary<string, TreeEntry>>(observer.InterruptedTreeSnapshot);
        RestoreTree(root, interrupted);

        string live = scenario.Subject switch
        {
            "lock" => StoreAt(root).ResolveLockPath(root, SquadDeploymentScope.Project),
            "receipt" => StoreAt(root).ResolveReceiptPath(root, SquadDeploymentScope.Project),
            _ => ToPlatformPath(root, scenario.Subject)
        };
        TreeEntry original = before[Path.GetRelativePath(root, live).Replace(Path.DirectorySeparatorChar, '/')];
        claim = ToPlatformPath(root, Assert.Single(interrupted, pair =>
            IsClaim(pair.Key) &&
            pair.Value.LinkTarget == original.LinkTarget &&
            (pair.Value.Content ?? []).SequenceEqual(original.Content ?? [])).Key);
        target = live;
        return before;
    }

    private static bool IsClaim(string path) =>
        Path.GetFileName(path).StartsWith("claimed-", StringComparison.Ordinal);

    /// <summary>Builds a lifecycle service over the in-memory state anchored on one project root.</summary>
    /// <param name="root">The project root, which is also its application-data directory.</param>
    /// <returns>The lifecycle service.</returns>
    private SquadLifecycleService LifecycleAt(string root)
    {
        InMemorySquadState fixtureState = new(stateRoot: root, existingFiles: Files);
        using FakeSquadReleaseSource releaseSource = FakeSquadReleaseSource.Failing(
            new NotImplementedException("A recovery test never downloads a release."));
        return SquadTestCommands.InMemoryLifecycle(
            fixtureState,
            releaseSource,
            FakeSquadRenderer.Empty());
    }
}
