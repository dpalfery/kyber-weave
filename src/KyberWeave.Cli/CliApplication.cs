using System.Reflection;
using KyberWeave.Application;
using KyberWeave.Cli.Commands.Agents;
using KyberWeave.Cli.Commands.Arbiter;
using KyberWeave.Cli.Commands.Docs;
using KyberWeave.Cli.Commands.Doctor;
using KyberWeave.Cli.Commands.Review;
using KyberWeave.Cli.Commands.Run;
using KyberWeave.Cli.Commands.Skills;
using KyberWeave.Cli.Commands.Squad;
using KyberWeave.Cli.Commands.Squad.Brief;
using KyberWeave.Cli.Commands.Update;
using KyberWeave.Cli.Commands.Utilities;
using KyberWeave.Cli.Composition;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Agents.Roster;
using KyberWeave.Core.Docs.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Spectre.Console.Cli;

namespace KyberWeave.Cli;

/// <summary>Assembles the kyber-weave command tree, shared by the entry point and the in-process tests.</summary>
internal static class CliApplication
{
    /// <summary>Builds the command tree over the application container.</summary>
    /// <param name="configure">Registers services before the application's own, so a registration made here (a fake in a test) wins.</param>
    internal static CommandApp Create(Action<IServiceCollection>? configure = null)
    {
        ServiceCollection services = [];
        configure?.Invoke(services);
        services.TryAddSingleton<IMcpDeclarationReader, McpDeclarationReader>();
        services.TryAddSingleton<DocsAnalysisCompositionFactories>();
        services.TryAddSingleton<IDocsAnalysisCommandService, RepositoryDocsAnalysisCommandService>();
        _ = services.AddSquadCliServices();
        _ = services.AddArbiterCliServices();
        _ = services.AddWeaveApplication();
        CommandApp app = new(new ServiceCollectionTypeRegistrar(services));
        app.Configure(config =>
        {
            config.SetApplicationName("kyber-weave");
            config.SetApplicationVersion($"kyber-weave {GetVersion()}");

            // Unrecognized options must hard-error rather than be silently discarded: relaxed
            // parsing accepted `squad install --path <dir>` verbatim, dropped the flag, and
            // deployed into the current directory (docs/plans/2026-09-23-squad-path-argument-safety.md).
            config.UseStrictParsing();

            // Every artifact that shapes agent behaviour is governed the same way, so the three
            // branches are deliberately symmetric: one per artifact class.

            // Skill Governance Command Branch
            config.AddBranch("skill", skill =>
            {
                skill.SetDescription("Author, validate and audit SKILL.md Agent Skills.");

                skill.AddCommand<ValidateCommand>("validate")
                    .WithDescription("Check skills against the Agent Skills open-format spec.")
                    .WithExample("skill", "validate", "./skills");

                skill.AddCommand<LintCommand>("lint")
                    .WithDescription("Score routing-readiness and detect name/description collisions.")
                    .WithExample("skill", "lint", "./skills", "--explain");

                skill.AddCommand<ScanCommand>("scan")
                    .WithDescription("Scan skills as a trust surface (injection, secrets, risky scripts).")
                    .WithExample("skill", "scan", "./skills", "--format", "sarif");

                skill.AddCommand<RouteCommand>("route")
                    .WithDescription("Simulate which skill fires for a prompt, or run a routing eval set.")
                    .WithExample("skill", "route", "\"reset my password\"", "--skills", "./skills")
                    .WithExample("skill", "route", "--eval", "./routing-tests.yml", "--skills", "./skills");

                skill.AddCommand<CatalogCommand>("catalog")
                    .WithDescription("Inventory all skills under a path (governance view).")
                    .WithExample("skill", "catalog", "./skills");

                skill.AddCommand<PackCommand>("pack")
                    .WithDescription("Bundle a skill into a Copilot Studio-compatible .zip.")
                    .WithExample("skill", "pack", "./skills/password-reset");

                skill.AddCommand<NewCommand>("new")
                    .WithDescription("Scaffold a spec-correct skill from a template.")
                    .WithExample("skill", "new", "password-reset", "--template", "sop");
            });

            // Agent Harness Governance Command Branch
            config.AddBranch("agent", agent =>
            {
                agent.SetDescription("Manage and audit AI coding harness agent definitions (.codex, .cursor, .claude, etc.).");

                agent.AddCommand<AgentValidateCommand>("validate")
                    .WithDescription("Validate harness agent manifests discovered as .harness/agents under the project root.")
                    .WithExample("agent", "validate", ".")
                    .WithExample("agent", "validate", ".", "--harness", "cursor");

                agent.AddCommand<AgentScanCommand>("scan")
                    .WithDescription("Scan agent prompts as a trust surface (secrets, safety-bypass directives).")
                    .WithExample("agent", "scan", ".", "--format", "sarif")
                    .WithExample("agent", "scan", ".", "--harness", "claude", "--format", "sarif");

                agent.AddCommand<AgentSyncCheckCommand>("sync-check")
                    .WithDescription("Verify role parity and instruction drift across harness folders.")
                    .WithExample("agent", "sync-check", ".");

                agent.AddCommand<AgentCatalogCommand>("catalog")
                    .WithDescription("Display the role x harness governance matrix.");
            });

            // Documentation Graph Governance Command Branch
            config.AddBranch("docs", docs =>
            {
                docs.SetDescription("Validate documentation frontmatter and its joins to the code graph.");

                docs.AddCommand<DocsInitCommand>("init")
                    .WithDescription(
                        "Scaffold host config, the catalog, and the ontology reference; deploy the authoring skill via APM.")
                    .WithExample("docs", "init", ".")
                    .WithExample("docs", "init", ".", "--docs-root", "docs", "--target", "claude,agent-skills");

                docs.AddCommand<DocsOnboardingCommand>("onboarding")
                    .WithDescription(
                        "Record this repository's answer to the onboarding question — done or declined — in " +
                        ".kyber-weave/kyber-weave.yml, and refresh the Config Reg block in AGENTS.md.")
                    .WithExample("docs", "onboarding", "done")
                    .WithExample("docs", "onboarding", "declined");

                docs.AddCommand<DocsValidateCommand>("validate")
                    .WithDescription("Check documentation frontmatter against the ontology schema (KW-DOC-SPEC-*).")
                    .WithExample("docs", "validate", ".")
                    .WithExample("docs", "validate", ".", "--merge-ready");

                docs.AddBranch("standards", standards =>
                {
                    standards.SetDescription("Inspect and migrate a host's technology, role and platform folders.");

                    standards.AddCommand<DocsStandardsMigrateCommand>("migrate")
                        .WithDescription(
                            "Rename each legacy standards README.md to the folder-prefixed standard and add the " +
                            "four files a folder holds.")
                        .WithExample("docs", "standards", "migrate", ".")
                        .WithExample("docs", "standards", "migrate", ".", "--dry-run");

                    standards.AddCommand<DocsStandardsDiffCommand>("diff")
                        .WithDescription(
                            "Show how a host's standards folder differs from the current template, and write nothing.")
                        .WithExample("docs", "standards", "diff", ".")
                        .WithExample("docs", "standards", "diff", ".", "csharp");
                });

                docs.AddCommand<DocsTasksCommand>("tasks")
                    .WithDescription(
                        "Derive a plan's task file (<plan>.tasks.yml) and its execution digest from the plan; write or check it (KW-DOC-TASKS-*).")
                    .WithExample("docs", "tasks", "docs/plans/2026-11-12-my-plan.md", "--write")
                    .WithExample("docs", "tasks", "docs/plans/2026-11-12-my-plan.md", "--check");

                docs.AddCommand<DocsPacketCommand>("packet")
                    .WithDescription(
                        "Print one task's packet for the worker dispatched on it: the plan is found from the repository, " +
                        "the task file is checked against it, and {worktree} is filled in (KW-DOC-TASKS-CLI-*).")
                    .WithExample("docs", "packet", "T1", "--agent", DeveloperTiers.Medium)
                    .WithExample("docs", "packet", "T2", "--prior-results", ".agent_scratchpad/T2/prior-results.md");

                docs.AddCommand<DocsCloseoutCommand>("closeout")
                    .WithDescription(DocsCloseoutCommand.Description)
                    .WithExample("docs", "closeout", "docs/plans/2026-11-12-my-plan.md")
                    .WithExample("docs", "closeout", "docs/plans/2026-11-12-my-plan.md", "--archive");
                docs.AddCommand<DocsFinalizeCommand>("finalize")
                    .WithDescription(DocsFinalizeCommand.Description)
                    .WithExample("docs", "finalize", "docs/plans/2026-11-12-my-plan.md", "--approval-mode", "autonomous", "--approval", "AUTONOMOUS_APPROVAL: approve-and-execute");

                docs.AddCommand<DocsDriftCommand>("drift")
                    .WithDescription("Resolve documented code references against the CodeGraph index (KW-DOC-DRIFT-*).")
                    .WithExample("docs", "drift", ".");

                docs.AddCommand<DocsExportGraphCommand>("export-graph")
                    .WithDescription("Export the documentation graph as nodes.jsonl and edges.jsonl.")
                    .WithExample("docs", "export-graph", ".", "--out", "./build/doc-graph");

                docs.AddCommand<DocsCatalogCommand>("catalog")
                    .WithDescription("Display doc-type coverage by component.")
                    .WithExample("docs", "catalog", ".");

                docs.AddCommand<DocsMcpWireCommand>("mcp-wire")
                    .WithDescription("Write the declared MCP servers into the named harnesses' repository-scope configuration.")
                    .WithExample("docs", "mcp-wire", ".")
                    .WithExample("docs", "mcp-wire", ".", "--target", "claude-code,opencode")
                    .WithExample("docs", "mcp-wire", ".", "--target", "factory", "--dry-run");

                docs.AddCommand<DocsMcpUnwireCommand>("mcp-unwire")
                    .WithDescription("Remove the MCP entries a previous mcp-wire wrote, refusing over any later edit.")
                    .WithExample("docs", "mcp-unwire", ".")
                    .WithExample("docs", "mcp-unwire", ".", "--target", "claude-code,opencode");

                docs.AddCommand<DocsMcpMigrateCommand>("mcp-migrate")
                    .WithDescription("Rename the retired MCP server keys of an existing install in place, refusing any entry it cannot prove is Kyber-Weave's.")
                    .WithExample("docs", "mcp-migrate", ".")
                    .WithExample("docs", "mcp-migrate", ".", "--target", "claude-code,declaration")
                    .WithExample("docs", "mcp-migrate", ".", "--target", "cursor", "--dry-run");

                docs.AddCommand<DocsIntegrityCheckCommand>("integrity-check")
                    .WithDescription("Find duplicate claims, potential conflicts, and ambiguous terminology.")
                    .WithExample("docs", "integrity-check", ".", "--format", "sarif")
                    .WithExample("docs", "integrity-check", ".", "--fail-on", "warning");

                docs.AddBranch("review", review =>
                {
                    review.SetDescription("Exchange bounded documentation candidates and reusable verdicts.");
                    review.AddCommand<DocsReviewExportCommand>("export")
                        .WithDescription("Export pending documentation analysis candidates for agent review.")
                        .WithExample("docs", "review", "export", ".", "--out", "candidates.json");
                    review.AddCommand<DocsReviewImportCommand>("import")
                        .WithDescription("Validate and atomically cache an agent verdict bundle.")
                        .WithExample("docs", "review", "import", ".", "--in", "verdicts.json");
                });

                docs.AddCommand<DocsGlossaryCommand>("glossary")
                    .WithDescription("Preview or merge managed glossary proposals from terminology analysis.")
                    .WithExample("docs", "glossary", ".")
                    .WithExample("docs", "glossary", ".", "--write");
            });

            // Kyber-Squad Unified Agent and Skill Deployment Command Branch
            config.AddBranch("squad", squad =>
            {
                squad.SetDescription("Manage unified agent and skill deployments across coding harnesses.");

                squad.AddCommand<SquadInstallCommand>("install")
                    .WithDescription("Deploy canonical agents and skills to coding harness directories.")
                    .WithExample("squad", "install", ".")
                    .WithExample("squad", "install", "--target", "codex,cursor")
                    .WithExample("squad", "install", "--global")
                    .WithExample("squad", "install", "--path", "./deploy")
                    .WithExample("squad", "install", "--target", "codex,cursor", "--yes")
                    .WithExample("squad", "install", "--target", "codex,cursor", "--version", "1.2.3");

                squad.AddCommand<SquadUpdateCommand>("update")
                    .WithDescription("Update an existing Squad deployment while preserving managed local edits.")
                    .WithExample("squad", "update", ".")
                    .WithExample("squad", "update", "--replace-managed")
                    .WithExample("squad", "update", "--global")
                    .WithExample("squad", "update", "--path", "./deploy")
                    .WithExample("squad", "update", "--replace-managed", "--yes")
                    .WithExample("squad", "update", "--version", "1.2.3");

                squad.AddCommand<SquadUninstallCommand>("uninstall")
                    .WithDescription("Remove deployed files and state recorded in the ownership receipt, for one harness or all.")
                    .WithExample("squad", "uninstall", "claude")
                    .WithExample("squad", "uninstall", "cursor", "--project")
                    .WithExample("squad", "uninstall", "--dry-run")
                    .WithExample("squad", "uninstall", "--global")
                    .WithExample("squad", "uninstall", "--path", "./deploy")
                    .WithExample("squad", "uninstall", "--yes");

                squad.AddCommand<SquadStatusCommand>("status")
                    .WithDescription("Verify deployed files and report local drift against the ownership receipt.")
                    .WithExample("squad", "status", ".")
                    .WithExample("squad", "status", "--global");

                squad.AddCommand<SquadDoctorCommand>("doctor")
                    .WithDescription("Diagnose prerequisites, toolchain availability, and deployment health.")
                    .WithExample("squad", "doctor")
                    .WithExample("squad", "doctor", "--global");

                squad.AddCommand<SquadPackCommand>("pack")
                    .WithDescription("Package canonical agents and skills into APM and plugin distribution archives.")
                    .WithExample("squad", "pack", "--format", "all", "--out", "./dist");

                squad.AddCommand<SquadRunCommand>("run")
                    .WithDescription("Launch an isolated harness instance configured with the active project preset.")
                    .WithExample("squad", "run", "claude")
                    .WithExample("squad", "run", "codex", "--", "--model", "custom-model");

                squad.AddCommand<SquadBriefCommand>("brief")
                    .WithDescription("Print only the parts of an agent's installed reference files that apply to this run.")
                    .WithExample("squad", "brief", "conductor", "--path", "plan", "--autonomy", "supervised")
                    .WithExample("squad", "brief", "architect", "--plan", "my-plan", "--format", "json");

                squad.AddBranch("copilot-prompt", copilotPrompt =>
                {
                    copilotPrompt.SetDescription("Opt in to replacing GitHub Copilot's top-level system prompt in VS Code. Off until installed.");

                    copilotPrompt.AddCommand<CopilotPromptInstallCommand>("install")
                        .WithDescription("Write the Kyber-Weave Copilot prompt and point VS Code's override setting at it. Affects every Copilot chat on this machine.")
                        .WithExample("squad", "copilot-prompt", "install", "--yes");

                    copilotPrompt.AddCommand<CopilotPromptUninstallCommand>("uninstall")
                        .WithDescription("Remove the override entry this install wrote and delete the prompt file. Leaves any other entry alone.")
                        .WithExample("squad", "copilot-prompt", "uninstall", "--yes");

                    copilotPrompt.AddCommand<CopilotPromptStatusCommand>("status")
                        .WithDescription("Show whether the prompt file is installed and whether each VS Code build's override entry points at it.")
                        .WithExample("squad", "copilot-prompt", "status");
                });

                squad.AddBranch("instance", instance =>
                {
                    instance.SetDescription("Manage harness preset instance folders.");

                    instance.AddCommand<SquadInstanceRemoveCommand>("remove")
                        .WithDescription("Remove an instance folder and its recorded state.")
                        .WithExample("squad", "instance", "remove", "--target", "claude", "--preset", "fast");
                });

                squad.AddBranch("preset", preset =>
                {
                    preset.SetDescription("Manage model preset profiles for harness deployments.");

                    preset.AddCommand<SquadPresetUseCommand>("use")
                        .WithDescription("Apply a model preset profile to target harnesses.")
                        .WithExample("squad", "preset", "use", "fast", "--target", "claude")
                        .WithExample("squad", "preset", "use", "fast", "--global");

                    preset.AddCommand<SquadPresetClearCommand>("clear")
                        .WithDescription("Clear model preset overrides and restore bundled models.")
                        .WithExample("squad", "preset", "clear", "--target", "claude")
                        .WithExample("squad", "preset", "clear", "--global");

                    preset.AddCommand<SquadPresetListCommand>("list")
                        .WithDescription("List available model preset profiles and their active usages.")
                        .WithExample("squad", "preset", "list");

                    preset.AddCommand<SquadPresetShowCommand>("show")
                        .WithDescription("Show resolved model profiles for a preset and target harness.")
                        .WithExample("squad", "preset", "show", "fast", "--target", "claude");
                });
            });

            // Kyber Utilities Command Branch — deploys Kyber-owned per-harness utility artifacts to
            // per-user staging locations and prints the activation snippet, without ever owning or
            // reading a harness settings file (ADR 0026). Its own branch, separate from Squad's.
            config.AddBranch("utilities", utilities =>
            {
                utilities.SetDescription("Deploy Kyber-owned per-harness utility artifacts without touching your settings.");

                utilities.AddBranch("statusline", statusline =>
                {
                    statusline.SetDescription("Deploy, inspect, diagnose, or remove the Kyber status-line artifacts.");

                    statusline.AddCommand<UtilitiesStatusLineDeployCommand>("deploy")
                        .WithDescription("Stage the Kyber-owned status-line artifacts and print the manual activation snippet.")
                        .WithExample("utilities", "statusline", "deploy")
                        .WithExample("utilities", "statusline", "deploy", "--target", "claude", "--dry-run");

                    statusline.AddCommand<UtilitiesStatusLineStatusCommand>("status")
                        .WithDescription("Report ok, missing, or drift for each owned status-line file.")
                        .WithExample("utilities", "statusline", "status");

                    statusline.AddCommand<UtilitiesStatusLineDoctorCommand>("doctor")
                        .WithDescription("Check owned files, the executable bit, and runtime prerequisites.")
                        .WithExample("utilities", "statusline", "doctor");

                    statusline.AddCommand<UtilitiesStatusLineRemoveCommand>("remove")
                        .WithDescription("Delete receipt-owned, unmodified status-line files.")
                        .WithExample("utilities", "statusline", "remove");
                });
            });

            // Code Review Command Branch — the deterministic half of the review system. The
            // council's judgement is a model's; the gate the judgement passes through is not.
            config.AddBranch("review", review =>
            {
                review.SetDescription("Run the declared review gates and compute the review verdict.");

                review.AddCommand<ReviewGatesCommand>("gates")
                    .WithDescription("Run the deterministic gates declared under review.gates.")
                    .WithExample("review", "gates", ".")
                    .WithExample("review", "gates", ".", "--out", "gates.json");

                review.AddCommand<ReviewCatalogueCommand>("catalogue")
                    .WithDescription("Print the catalogue review: block for the declared technologies without writing any file.")
                    .WithExample("review", "catalogue", ".")
                    .WithExample("review", "catalogue", ".", "--technology", "go");

                review.AddCommand<ReviewSuppressionsCommand>("suppressions")
                    .WithDescription("Refuse a warning suppression the change adds unless it states a reason, judging " +
                                     "added lines only.")
                    .WithExample("review", "suppressions", ".")
                    .WithExample("review", "suppressions", ".", "--base", "origin/main");

                review.AddCommand<ReviewRulesCommand>("rules")
                    .WithDescription("Check a change against the project's own structure rules in .kyber-weave/review-rules.json, without a model.")
                    .WithExample("review", "rules", ".")
                    .WithExample("review", "rules", ".", "--base", "origin/main")
                    .WithExample("review", "rules", ".", "--all");

                review.AddCommand<ReviewTestProofCommand>("test-proof")
                    .WithDescription("Run the tests and keep the proof that they passed on exactly this code. The test command follows '--'.")
                    .WithExample("review", "test-proof", ".", "--", "dotnet", "test", "-c", "Release");

                review.AddBranch("skeptic", skeptic =>
                {
                    skeptic.SetDescription("Review a change, with code for what code can check and workers for what needs judgment.");
                    skeptic.AddCommand<ReviewSkepticCheckCommand>("check")
                        .WithDescription("Report what code alone can find in a change: broken project rules, untested lines and methods that look alike.")
                        .WithExample("review", "skeptic", "check", ".")
                        .WithExample("review", "skeptic", "check", ".", "--base", "origin/main");
                    skeptic.AddCommand<ReviewSkepticStartCommand>("start")
                        .WithDescription("Start a review: run the checks that need no judgment and write an assignment for each worker.")
                        .WithExample("review", "skeptic", "start", ".", "--intent", "issue.md")
                        .WithExample("review", "skeptic", "start", ".", "--intent", "\"Retry a failed upload three times.\"", "--base", "origin/main");
                    skeptic.AddCommand<ReviewSkepticNextCommand>("next")
                        .WithDescription("Read what the workers wrote and print what comes next: more work for them, or the report.")
                        .WithExample("review", "skeptic", "next", ".kyber-weave/cache/skeptic/20270101-120000000");
                    skeptic.AddCommand<ReviewSkepticToolsCommand>("tools")
                        .WithDescription("Say which lookups the workers of all reviews on this machine used, and which ones nobody did.")
                        .WithExample("review", "skeptic", "tools");
                });

                review.AddCommand<ReviewMigrateTaskGatesCommand>("migrate-task-gates")
                    .WithDescription("Rewrite the host's agent-keyed task gates as technology-keyed gates, showing the " +
                                     "change before writing it.")
                    .WithExample("review", "migrate-task-gates", ".")
                    .WithExample("review", "migrate-task-gates", ".", "--write");

                review.AddCommand<ReviewDuplicatesCommand>("duplicates")
                    .WithDescription("Find symbols whose bodies are duplicated across the tree, from the CodeGraph index.")
                    .WithExample("review", "duplicates", ".")
                    .WithExample("review", "duplicates", ".", "--out", "duplicates.json");

                review.AddCommand<ReviewCycleCommand>("cycle")
                    .WithDescription(ReviewCycleCommand.Description)
                    .WithExample("review", "cycle", ".", "--task", "my-task");

                review.AddCommand<ReviewSeatsCommand>("seats")
                    .WithDescription(ReviewSeatsCommand.Description)
                    .WithExample("review", "seats", ".", "--base", "origin/main");

                review.AddCommand<ReviewVerdictCommand>("verdict")
                    .WithDescription(ReviewVerdictCommand.Description)
                    .WithExample("review", "verdict", ".", "--seats", "seats", "--gates", "gates.json", "--out", "findings.json");
            });

            // Run Lifecycle Command Branch — the step before anyone investigates or plans: fetch, pick the base,
            // and put the work on the branch it belongs on. Its own branch because a run is a workflow over a
            // repository, not a governed artifact class.
            config.AddBranch("run", run =>
            {
                run.SetDescription("Start a run on its own branch, and deliver it as a draft pull request when it is finished.");

                run.AddCommand<RunStartCommand>("start")
                    .WithDescription(
                        "Fetch origin, resolve the base branch, compare the failing build's version, and create the " +
                        "run's branch from the right remote base.")
                    .WithExample("run", "start", "--harness", "claude", "--type", "fix", "--slug", "tighten-the-gate")
                    .WithExample(
                        "run", "start", "--harness", "commandcode", "--type", "fix", "--slug",
                        "arbiter-global-block-identity", "--failing-version", "0.1.2")
                    .WithExample(
                        "run", "start", "--harness", "claude", "--type", "fix", "--slug", "tighten-the-gate",
                        "--resume", "claude/fix/existing-fix", "--json");

                run.AddCommand<RunDeliverCommand>("deliver")
                    .WithDescription(RunDeliverCommand.Description)
                    .WithExample("run", "deliver", ".", "--summary", "Plans now finalize through a tool, so a run saves a minute per plan.");

                run.AddCommand<RunIntegrateCommand>("integrate")
                    .WithDescription(RunIntegrateCommand.Description)
                    .WithExample("run", "integrate", "--task", "T3")
                    .WithExample("run", "integrate", "--task", "T3", "--run-worktree", "../run", "--path", "../task");
            });

            // Kyber-Arbiter Human Surfaces — validate, list, inspect, dry-run, audit,
            // and the provider setup, status and doctor verbs.
            config.AddBranch("arbiter", arbiter =>
            {
                arbiter.SetDescription("Validate Arbiter configuration and inspect rules, plans, evaluations and the decision log.");

                arbiter.AddCommand<ArbiterValidateCommand>("validate")
                    .WithDescription("Validate the arbiter: section, the user override and the shipped rules.")
                    .WithExample("arbiter", "validate", ".");

                arbiter.AddCommand<ArbiterRulesCommand>("rules")
                    .WithDescription("List each rule's id, trigger, step, question, answers, effects and facts.")
                    .WithExample("arbiter", "rules", "--trigger", "delegate");

                arbiter.AddCommand<ArbiterPlanCommand>("plan")
                    .WithDescription("Print what the parser understood for a plan file.")
                    .WithExample("arbiter", "plan", "docs/plans/plan.md");

                arbiter.AddCommand<ArbiterEvalCommand>("eval")
                    .WithDescription("Evaluate a recorded event offline through the evaluator's dry run.")
                    .WithExample("arbiter", "eval", "--trigger", "delegate", "--event", "./event.json", "--provider", "none");

                arbiter.AddCommand<ArbiterSectionsCommand>("sections")
                    .WithDescription("List the sections of a markdown document with their id and line range, for a task.")
                    .WithExample("arbiter", "sections", "--path", "docs/guide.md", "--task", "Change the install steps.");

                arbiter.AddCommand<ArbiterCommentCommand>("comment")
                    .WithDescription("Classify one bot review comment as real, nitpick or already-fixed, and record the decision.")
                    .WithExample("arbiter", "comment", "--path", "src/Widget.cs", "--line", "12", "--body", "Rename this variable.");

                arbiter.AddCommand<ArbiterAuditCommand>("audit")
                    .WithDescription("Report unpaired, undecided and unmarked dispatches from the ledger.")
                    .WithExample("arbiter", "audit", "--plan", "docs/plans/plan.md");

                arbiter.AddCommand<ArbiterTuneCommand>("tune")
                    .WithDescription("Score the step-1 answers in the decision log and show what each threshold would flip.")
                    .WithExample("arbiter", "tune", ".", "--thresholds", "0.5,0.6,0.7", "--json");

                arbiter.AddCommand<ArbiterSetupCommand>("setup")
                    .WithDescription("Choose the provider and store the TypeSafe key for the endpoint origin.")
                    .WithExample("arbiter", "setup", "--provider", "systemone", "--key-stdin");

                arbiter.AddCommand<ArbiterStatusCommand>("status")
                    .WithDescription("Show the provider, model, endpoint origin and whether a key was found.")
                    .WithExample("arbiter", "status");

                arbiter.AddCommand<ArbiterDoctorCommand>("doctor")
                    .WithDescription("Diagnose the Arbiter configuration, key, log ignore, binary and guard.")
                    .WithExample("arbiter", "doctor");

                arbiter.AddCommand<ArbiterInstallCommand>("install")
                    .WithDescription("Install the Arbiter hooks and provider for a target in one run.")
                    .WithExample("arbiter", "install", "--target", "kilo", "--provider", "none")
                    .WithExample("arbiter", "install", "--target", "kilo", "--provider", "systemone", "--key-stdin");

                arbiter.AddCommand<ArbiterUninstallCommand>("uninstall")
                    .WithDescription("Remove Arbiter-owned hooks and plugin files for a target.")
                    .WithExample("arbiter", "uninstall", "--target", "kilo");
            });

            // Repository documentation tooling: the CodeGraph index and the live docs MCP server. Repository-scoped, so it
            // is a top-level verb rather than a squad or docs subcommand; `squad doctor` diagnoses a deployment instead.
            config.AddCommand<DoctorCommand>("doctor")
                .WithDescription("Check the repository's CodeGraph index and docs MCP server, and provision the index.")
                .WithExample("doctor", "--check")
                .WithExample("doctor", "--provision")
                .WithExample("doctor", ".", "--provision", "--index-timeout", "1200");

            // Distribution: replace the running Release binaries. Not an artifact-class branch.
            config.AddCommand<UpdateCommand>("update")
                .WithDescription("Replace the installed CLI and MCP binaries from a GitHub Release.")
                .WithExample("update")
                .WithExample("update", "--release-candidate")
                .WithExample("update", "0.2.0")
                .WithExample("update", "--no-mcp");
        });

        return app;
    }

    internal static string GetVersion()
    {
        Assembly assembly = typeof(CliApplication).Assembly;
        string? infoVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            int plusIndex = infoVersion.IndexOf('+', StringComparison.Ordinal);
            return plusIndex >= 0 ? infoVersion[..plusIndex] : infoVersion;
        }

        Version? nameVersion = assembly.GetName().Version;
        if (nameVersion is not null) return nameVersion.ToString();

        return "0.0.0";
    }
}
