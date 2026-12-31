using KyberWeave.Core.Arbiter.Facts;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Contract for task 1.6 (classification): the header grammar and strip rule,
/// target classes from the embedded catalog, caller inference, every
/// classification row and planner marker, the unmarked pass-through without
/// host configuration, and multi-dispatch events.
/// RED: <see cref="HeaderBlock"/>, <see cref="TriggerClassifier"/> and
/// <see cref="ArbiterEvent"/> do not exist yet.
/// </summary>
public sealed class ArbiterClassificationTests
{
    private static ArbiterEvent Dispatch(
        string prompt,
        string? target = "dev-medium",
        string harness = "antigravity",
        string phase = "pre",
        string? harnessCaller = null,
        string? renderedCaller = null,
        string? assertedCaller = null,
        bool isDispatch = true) =>
        new()
        {
            Harness = harness,
            Phase = phase,
            Target = target,
            Prompt = prompt,
            HarnessCaller = harnessCaller,
            RenderedCaller = renderedCaller,
            AssertedCaller = assertedCaller,
            IsDispatch = isDispatch,
        };

    private static string Marked(string body, string extraHeaders = "") =>
        string.IsNullOrEmpty(extraHeaders)
            ? $"KYBER-ARBITER: true\n\n{body}"
            : $"KYBER-ARBITER: true\n{extraHeaders}\n\n{body}";

    // ---- Header grammar (design section 5) ----

    [Fact]
    public void HeaderGrammar_ClosedSetHasNoFilesHeader()
    {
        HeaderBlock block = HeaderBlock.Parse("FILES: src/a.cs\nKYBER-ARBITER: true\n\nbody");

        // FILES: is not a header, so the block ends before it starts: empty.
        Assert.Empty(block.Headers);
        Assert.Equal(0, block.LineCount);
        Assert.DoesNotContain("FILES", HeaderBlock.ClosedNames);
    }

    [Fact]
    public void HeaderGrammar_ParsesKnownHeadersAtStartOnly()
    {
        HeaderBlock block = HeaderBlock.Parse(
            "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/plan.md\nTASK: T3\n\nDo work.");

        Assert.Equal("true", block.Headers["KYBER-ARBITER"]);
        Assert.Equal("docs/plans/plan.md", block.Headers["PLAN_FILE"]);
        Assert.Equal("T3", block.Headers["TASK"]);
        Assert.Equal(3, block.LineCount);
        Assert.True(block.IsMarked);
    }

    [Fact]
    public void HeaderGrammar_BlockEndsAtFirstNonMatchingLine()
    {
        HeaderBlock block = HeaderBlock.Parse(
            "KYBER-ARBITER: true\nSTATUS: ARBITER_ESCALATION\n\nbody");

        // STATUS: is not a header name, so the block is one line.
        Assert.Single(block.Headers);
        Assert.Equal(1, block.LineCount);
    }

    [Fact]
    public void HeaderGrammar_NamesAreCaseSensitive()
    {
        HeaderBlock block = HeaderBlock.Parse("kyber-arbiter: true\n\nbody");

        Assert.Empty(block.Headers);
        Assert.Equal(0, block.LineCount);
    }

    [Fact]
    public void HeaderGrammar_DuplicateNameLeavesFactAbsent()
    {
        HeaderBlock block = HeaderBlock.Parse("TASK: T1\nTASK: T2\n\nbody");

        Assert.DoesNotContain("TASK", block.Headers.Keys);
        Assert.Equal(2, block.LineCount);
    }

    [Theory]
    [InlineData("PLAN_FILE: /abs\nPLAN_FILE: docs/plans/plan.md\n\nwork", "PLAN_FILE")]
    [InlineData("TASK: bad value\nTASK: T1\n\nwork", "TASK")]
    public void HeaderGrammar_InvalidThenValidSightingLeavesFactAbsent(string prompt, string name)
    {
        HeaderBlock block = HeaderBlock.Parse(prompt);

        Assert.DoesNotContain(name, block.Headers.Keys);
        Assert.Contains(name, block.RejectedNames);
    }

    [Theory]
    [InlineData("PLAN_FILE: /tmp/evil/docs/plans/x.md\n\nINTAKE: docs/todo/item.md")]
    [InlineData("TASK: bad value\n\nWrite the plan.")]
    [InlineData("KYBER-ARBITER: true\nKYBER-ARBITER: true\n\nWrite the plan.")]
    [InlineData("KYBER-ARBITER: false\n\nWrite the plan.")]
    public void Classification_RejectedHeaderOnProjectWideHarnessStaysGated(string prompt)
    {
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "architect", harness: "factory"),
            "architect",
            prompt);

        Assert.Equal("delegate.planner", plan.Trigger);
        Assert.Equal("conductor", plan.Caller);
    }

    [Fact]
    public void HeaderGrammar_MalformedValuesLeaveFactAbsent()
    {
        HeaderBlock emptyMarker = HeaderBlock.Parse("KYBER-ARBITER: \n\nbody");
        Assert.DoesNotContain("KYBER-ARBITER", emptyMarker.Headers.Keys);

        HeaderBlock badLens = HeaderBlock.Parse("LENS: not-a-lens\n\nbody");
        Assert.DoesNotContain("LENS", badLens.Headers.Keys);

        HeaderBlock badRefute = HeaderBlock.Parse("REFUTE: security/BAD_SLUG!\n\nbody");
        Assert.DoesNotContain("REFUTE", badRefute.Headers.Keys);

        HeaderBlock badTask = HeaderBlock.Parse("TASK: not a task id!\n\nbody");
        Assert.DoesNotContain("TASK", badTask.Headers.Keys);

        HeaderBlock goodRefute = HeaderBlock.Parse("REFUTE: security/key-in-argv\n\nbody");
        Assert.Equal("security/key-in-argv", goodRefute.Headers["REFUTE"]);
    }

    [Fact]
    public void HeaderStrip_RemovesBlockAndOneBlankLine()
    {
        string prompt = "KYBER-ARBITER: true\nPLAN_FILE: docs/plans/plan.md\n\nDo the work.";
        Assert.Equal("Do the work.", HeaderBlock.Strip(prompt));
    }

    [Fact]
    public void HeaderStrip_WithoutBlockReturnsPromptUnchanged()
    {
        const string Prompt = "Do the work with `src/a.cs`.";
        Assert.Equal(Prompt, HeaderBlock.Strip(Prompt));
    }

    // ---- Target classes (design section 4.1, from the embedded catalog) ----

    [Fact]
    public void TargetClasses_FollowTheCatalogProfiles()
    {
        Assert.Equal("implementation", TriggerClassifier.TargetClassFor("dev-medium"));
        Assert.Equal("implementation", TriggerClassifier.TargetClassFor("dev-medium"));
        Assert.Equal("planner", TriggerClassifier.TargetClassFor("architect"));
        Assert.Equal("planner", TriggerClassifier.TargetClassFor("product-owner"));
        Assert.Equal("read-only", TriggerClassifier.TargetClassFor("review-triage"));
        Assert.Equal("read-only", TriggerClassifier.TargetClassFor("code-reviewer"));
        Assert.Equal("read-only", TriggerClassifier.TargetClassFor("review-lens"));
        Assert.Equal("not-squad", TriggerClassifier.TargetClassFor("some-fallback-target"));
        Assert.Equal("not-squad", TriggerClassifier.TargetClassFor(null));
    }

    // ---- Caller resolution (design section 4.2) ----

    [Fact]
    public void CallerInference_PlanFileOrTaskMeansConductor()
    {
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(Marked("work", "PLAN_FILE: docs/plans/plan.md"), target: "dev-medium"),
            "dev-medium",
            Marked("work", "PLAN_FILE: docs/plans/plan.md"));

        Assert.Equal("conductor", plan.Caller);

        TriggerClassification task = TriggerClassifier.ClassifySingle(
            Dispatch(Marked("work", "TASK: T3"), target: "dev-medium"),
            "dev-medium",
            Marked("work", "TASK: T3"));

        Assert.Equal("conductor", task.Caller);
    }

    [Fact]
    public void CallerInference_LensOrRefuteMeansCodeReviewer()
    {
        TriggerClassification lens = TriggerClassifier.ClassifySingle(
            Dispatch(Marked("review", "LENS: security"), target: "review-lens"),
            "review-lens",
            Marked("review", "LENS: security"));

        Assert.Equal("code-reviewer", lens.Caller);

        TriggerClassification @refute = TriggerClassifier.ClassifySingle(
            Dispatch(Marked("claim", "REFUTE: security/key-in-argv"), target: "review-lens"),
            "review-lens",
            Marked("claim", "REFUTE: security/key-in-argv"));

        Assert.Equal("code-reviewer", @refute.Caller);
    }

    [Fact]
    public void CallerInference_PlannerTargetMeansConductor()
    {
        string prompt = Marked("INTAKE: docs/todo/item.md");
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "architect"),
            "architect",
            prompt);

        Assert.Equal("conductor", plan.Caller);
    }

    [Theory]
    [InlineData("factory")]
    [InlineData("antigravity")]
    public void Classification_UnmarkedPlannerTargetOnProjectWideHarness_IsEvaluatedWithNoCallerInvented(string harness)
    {
        // The catalog names the target, so the dispatch is evaluated; nothing names the caller, so it is
        // not taken for the conductor and only rules that allow an unnamed caller apply.
        const string Prompt = "Plan the upgrade.";
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(Prompt, target: "architect", harness: harness),
            "architect",
            Prompt);

        Assert.Equal("investigate", plan.Trigger);
        Assert.Null(plan.Caller);
    }

    [Fact]
    public void Classification_UnmarkedPlannerTargetOnTrustedHarnessStaysGated()
    {
        const string Prompt = "Plan the upgrade.";
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(Prompt, target: "architect", harness: "claude"),
            "architect",
            Prompt);

        Assert.Equal("delegate.planner", plan.Trigger);
        Assert.Equal("conductor", plan.Caller);
    }

    [Fact]
    public void Classification_UnmarkedPlanFileHeaderStillInfersConductor()
    {
        const string Prompt = "PLAN_FILE: docs/plans/plan.md\n\nwork";
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(Prompt, target: "architect", harness: "factory"),
            "architect",
            Prompt);

        Assert.Equal("delegate.planner", plan.Trigger);
    }

    [Fact]
    public void CallerInference_MarkerOnlyStaysUnidentified()
    {
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(Marked("work"), target: "dev-medium", harness: "antigravity"),
            "dev-medium",
            Marked("work"));

        Assert.Null(plan.Caller);
    }

    [Fact]
    public void CallerResolution_HarnessPayloadOutranksRenderedCaller()
    {
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(
                Marked("work", "PLAN_FILE: docs/plans/plan.md\nTASK: T3"),
                target: "dev-medium",
                harness: "claude",
                harnessCaller: "conductor",
                renderedCaller: "architect"),
            "dev-medium",
            Marked("work", "PLAN_FILE: docs/plans/plan.md\nTASK: T3"));

        Assert.Equal("conductor", plan.Caller);
    }

    // ---- Classification rows (design section 4.3) ----

    [Fact]
    public void Classification_ConductorImplementationIsDelegate()
    {
        string prompt = Marked("Implement.", "PLAN_FILE: docs/plans/plan.md\nTASK: T3");
        TriggerClassification pre = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "dev-medium", harness: "claude", harnessCaller: "conductor"),
            "dev-medium",
            prompt);

        Assert.Equal("delegate", pre.Trigger);

        TriggerClassification post = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "dev-medium", harness: "claude", harnessCaller: "conductor", phase: "post"),
            "dev-medium",
            prompt);

        Assert.Equal("delegate.returned", post.Trigger);
    }

    [Fact]
    public void Classification_ConductorPlannerIsDelegatePlanner()
    {
        string prompt = Marked("INTAKE: docs/todo/item.md", "PLAN_FILE: docs/plans/plan.md");
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "architect", harness: "claude", harnessCaller: "conductor"),
            "architect",
            prompt);

        Assert.Equal("delegate.planner", plan.Trigger);
        Assert.NotNull(plan.Marker);
    }

    [Fact]
    public void Classification_ConductorReadOnlyIsInvestigate()
    {
        string prompt = Marked("Review.", "PLAN_FILE: docs/plans/plan.md\nTASK: T3");
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "review-triage", harness: "claude", harnessCaller: "conductor"),
            "review-triage",
            prompt);

        Assert.Equal("investigate", plan.Trigger);
    }

    [Fact]
    public void Classification_CodeReviewerLensIsLensSpawn()
    {
        string prompt = Marked("Apply lens.", "LENS: security");
        TriggerClassification pre = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "review-lens", harness: "claude", harnessCaller: "code-reviewer"),
            "review-lens",
            prompt);

        Assert.Equal("lens.spawn", pre.Trigger);

        TriggerClassification post = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "review-lens", harness: "claude", harnessCaller: "code-reviewer", phase: "return"),
            "review-lens",
            prompt);

        Assert.Equal("lens.returned", post.Trigger);
    }

    [Theory]
    [InlineData("conductor", "review-lens", "LENS: security", "lens.spawn")]
    [InlineData("conductor", "review-triage", "LENS: static-analysis-triage", "lens.spawn")]
    [InlineData("conductor", "review-lens", "REFUTE: security/key-in-argv", "refute.spawn")]
    [InlineData("bug-crusher", "review-lens", "LENS: correctness", "lens.spawn")]
    public void Classification_SeatingTheCouncilForTheReviewerIsTheSameSpawnAsTheReviewers(
        string caller, string target, string header, string trigger)
    {
        string prompt = Marked("Apply lens.", header);
        TriggerClassification seat = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: target, harness: "copilot-cli", harnessCaller: caller),
            target,
            prompt);

        Assert.Equal(trigger, seat.Trigger);
    }

    /// <summary>
    /// On Factory the kw-review-council skill seats the council from the main session, whose hook names no
    /// caller: a marked seat dispatch is still the reviewer's lens or refutation spawn.
    /// </summary>
    [Theory]
    [InlineData("review-lens", "LENS: security", "lens.spawn")]
    [InlineData("review-triage", "LENS: dependency-supply-chain", "lens.spawn")]
    [InlineData("review-lens", "REFUTE: security/key-in-argv", "refute.spawn")]
    public void Classification_ASeatTheMainSessionStartsOnFactoryIsTheReviewersSpawn(
        string target, string header, string trigger)
    {
        string prompt = Marked("Packet: /tmp/cycle-1/packets/seat.md", header);
        TriggerClassification seat = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: target, harness: "factory"),
            target,
            prompt);

        Assert.Equal(trigger, seat.Trigger);
    }

    [Fact]
    public void Classification_CodeReviewerRefuteIsRefuteSpawn()
    {
        string prompt = Marked("finding yaml", "REFUTE: security/key-in-argv");
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "review-lens", harness: "claude", harnessCaller: "code-reviewer"),
            "review-lens",
            prompt);

        Assert.Equal("refute.spawn", plan.Trigger);
    }

    [Fact]
    public void Classification_ArchitectOtherTargetIsInvestigate()
    {
        string prompt = Marked("Look around.");
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "dev-medium", harness: "claude", harnessCaller: "architect"),
            "dev-medium",
            prompt);

        // An identified caller outside its roster still classifies; ROSTER-001 escalates it.
        Assert.Equal("investigate", plan.Trigger);
    }

    [Fact]
    public void Classification_UnidentifiedMarkedReadOnlyWithoutPlanOrTaskIsInvestigate()
    {
        string prompt = Marked("Look around.");
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "research-agent", harness: "antigravity"),
            "research-agent",
            prompt);

        Assert.Equal("investigate", plan.Trigger);
    }

    [Fact]
    public void Classification_PlannerIgnoresTaskHeader()
    {
        string prompt = Marked("INTAKE: docs/todo/item.md", "PLAN_FILE: docs/plans/plan.md\nTASK: T3");
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "architect", harness: "claude", harnessCaller: "conductor"),
            "architect",
            prompt);

        Assert.Equal("delegate.planner", plan.Trigger);
    }

    // ---- Planner markers (design section 4.4) ----

    [Theory]
    [InlineData("INTAKE: docs/todo/item.md")]
    [InlineData("FINDINGS:")]
    [InlineData("STATUS: ARBITER_ESCALATION")]
    [InlineData("FINALIZE")]
    public void PlannerMarkers_Recognised(string markerLine)
    {
        string extra = markerLine == "FINALIZE" ? "PLAN_FILE: docs/plans/plan.md" : string.Empty;
        string prompt = string.IsNullOrEmpty(extra)
            ? $"KYBER-ARBITER: true\n\n{markerLine}\n"
            : $"KYBER-ARBITER: true\n{extra}\n\n{markerLine}\n";

        Assert.NotNull(TriggerClassifier.PlannerMarkerFor(prompt, HeaderBlock.Parse(prompt).Headers));
    }

    [Fact]
    public void PlannerMarkers_SpecPhaseNeedsFeatureAndPhase()
    {
        string prompt = "KYBER-ARBITER: true\n\nFEATURE: search\nPHASE: design\n";
        Assert.NotNull(TriggerClassifier.PlannerMarkerFor(prompt, HeaderBlock.Parse(prompt).Headers));

        string reversed = "KYBER-ARBITER: true\n\nPHASE: tasks\nFEATURE: search\n";
        Assert.NotNull(TriggerClassifier.PlannerMarkerFor(reversed, HeaderBlock.Parse(reversed).Headers));

        string oneLine = "KYBER-ARBITER: true\n\nFEATURE: search\n";
        Assert.Null(TriggerClassifier.PlannerMarkerFor(oneLine, HeaderBlock.Parse(oneLine).Headers));
    }

    // ---- Pass-through without host configuration (Req 6.4) ----

    [Fact]
    public void Classification_UnmarkedUnidentifiedPassesWithoutConfig()
    {
        static KyberWeave.Core.Configuration.KyberWeaveConfig Fail() =>
            throw new InvalidOperationException("must not load .kyber-weave/kyber-weave.yml");

        ArbiterEvent ev = Dispatch("Do anything with `src/a.cs`.", target: "explore", harness: "antigravity");
        IReadOnlyList<TriggerClassification> rows = TriggerClassifier.Classify(ev, Fail);

        TriggerClassification single = Assert.Single(rows);
        Assert.Null(single.Trigger);
        Assert.True(single.PassedWithoutConfig);
    }

    [Theory]
    [InlineData("antigravity", "investigate")]
    [InlineData("copilot-cli", "delegate")]
    [InlineData("claude", "investigate")]
    public void Classification_UnmarkedUnidentifiedDispatchToASquadAgent_IsEvaluated(string harness, string expected)
    {
        ArbiterEvent ev = Dispatch("Do anything with `src/a.cs`.", target: "dev-medium", harness: harness);

        TriggerClassification single = Assert.Single(TriggerClassifier.Classify(ev));

        // On Copilot CLI no caller is the root session's, so its writer dispatch is a delegation (ADR 0082).
        Assert.Equal(expected, single.Trigger);
        Assert.Null(single.Caller);
    }

    [Fact]
    public void Classification_NonDispatchClassifiedWithoutConfig()
    {
        static KyberWeave.Core.Configuration.KyberWeaveConfig Fail() =>
            throw new InvalidOperationException("must not load .kyber-weave/kyber-weave.yml");

        ArbiterEvent ev = Dispatch("output text", target: null, isDispatch: false);
        IReadOnlyList<TriggerClassification> rows = TriggerClassifier.Classify(ev, Fail);

        TriggerClassification single = Assert.Single(rows);
        Assert.Null(single.Trigger);
        Assert.True(single.PassedWithoutConfig);
    }

    [Fact]
    public void Classification_MultiDispatchEventClassifiesEach()
    {
        ArbiterEvent ev = new ArbiterEvent
        {
            Harness = "antigravity",
            Phase = "pre",
            HarnessCaller = "conductor",
            IsDispatch = true,
            Dispatches =
            [
                new ArbiterDispatch("dev-medium", Marked("One.", "PLAN_FILE: docs/plans/plan.md\nTASK: T1")),
                new ArbiterDispatch("dev-medium", Marked("Two.", "PLAN_FILE: docs/plans/plan.md\nTASK: T2")),
            ],
        };

        IReadOnlyList<TriggerClassification> rows = TriggerClassifier.Classify(ev);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal("delegate", row.Trigger));
        Assert.Equal("dev-medium", rows[0].Target);
        Assert.Equal("dev-medium", rows[1].Target);
    }

    [Fact]
    public void Classification_GateTargetIsGateSelect()
    {
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch("select", target: "gate", harness: "antigravity"),
            "gate",
            "select");

        Assert.Equal("gate.select", plan.Trigger);
    }

    [Fact]
    public void Classification_NoIndexInferenceForPlanIdentity()
    {
        // The body names a plan path, but without headers nothing is inferred.
        TriggerClassification plan = TriggerClassifier.ClassifySingle(
            Dispatch("Read docs/plans/other.md and implement `src/a.cs`.", target: "dev-medium", harness: "antigravity"),
            "dev-medium",
            "Read docs/plans/other.md and implement `src/a.cs`.");

        Assert.Null(plan.Caller);
        Assert.DoesNotContain("PLAN_FILE", plan.Headers.Keys);
    }

    /// <summary>
    /// A <c>RUN-START: true</c> dispatch is an investigate, never a delegate.
    /// </summary>
    /// <remarks>
    /// The marker exists because the conductor may have no shell: it hands the run-start step to a
    /// worker instead of running the tool itself. That worker gets no <c>PLAN_FILE</c>, and
    /// <c>KW-ARB-PLAN-001</c> escalates a <c>delegate</c> carrying no plan, so classifying this
    /// dispatch as <c>delegate</c> would refuse the very route the marker was created for. Classifying
    /// it as <c>investigate</c> keeps the roster check and <c>KW-ARB-READONLY-001</c> doing their work
    /// over it.
    /// </remarks>
    [Fact]
    public void Classification_RunStartMarkerIsInvestigateNotDelegate()
    {
        // dev-medium is an implementation-class target, so conductor-to-implementation is otherwise
        // the textbook delegate row. Only the marker separates the two.
        string prompt = Marked("RUN-START: true\n\nRun the run-start step and report the facts.");

        TriggerClassification runStart = TriggerClassifier.ClassifySingle(
            Dispatch(prompt, target: "dev-medium", harness: "antigravity", harnessCaller: "conductor"),
            "dev-medium",
            prompt);

        Assert.NotEqual("delegate", runStart.Trigger);
        Assert.Equal("investigate", runStart.Trigger);
    }
}
