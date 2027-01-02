using KyberWeave.Application;
using KyberWeave.Cli.Commands.Arbiter;
using KyberWeave.Cli.Commands.Docs;
using KyberWeave.Cli.Commands.Review;
using KyberWeave.Cli.Composition;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Docs.Mcp;
using KyberWeave.Core.Doctor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Spectre.Console;
using Spectre.Console.Cli;

namespace KyberWeave.Tests;

/// <summary>
/// The in-process CLI boundary the command-driving suites assemble when a case has to run a real
/// <see cref="CommandApp"/> rather than call a command instance.
/// </summary>
/// <remarks>
/// <para>
/// A CLI app is a wiring claim, not a fixture value: the branch names, the command names and the
/// application name are what a suite asserts the product registers. Assembling that shape
/// independently in each suite is what lets one suite test a differently composed CLI than
/// another, so a registration defect passes the one that still matches and fails the one that
/// does not. Building it once here means a registration change lands in every suite at the same
/// time, which is the property the suites are protecting rather than something they duplicate.
/// </para>
/// <para>
/// The presets are compositions, not conveniences. Each names a branch set a suite actually
/// drives, so a caller asks for "docs init plus review gates" instead of re-listing both
/// registrations and drifting from the suite beside it. What genuinely varies between presets —
/// whether parsing is strict, and which branches are registered — is what the private builder
/// takes. Nothing else is a parameter: a knob no caller turns is a second implementation waiting
/// to diverge.
/// </para>
/// </remarks>
internal static class CommandAppFixture
{
    /// <summary>
    /// The name the product's own entry point sets, so text rendered from a test names the real
    /// tool rather than the test assembly.
    /// </summary>
    /// <remarks>
    /// Every preset carries it, including the two suites that once omitted it. The name is read
    /// only by help and usage rendering — the product sets it in one place, <c>Program.cs</c> — and
    /// neither of those suites asserts on that text, so naming the app changes nothing either of
    /// them observes. A preset that left the name unset would be testing a differently branded app
    /// for no reason anyone could point at.
    /// </remarks>
    private const string ApplicationName = "kyber-weave";

    /// <summary>
    /// The <c>docs init</c> boundary: the <c>docs</c> branch and its single <c>init</c> command,
    /// with parsing left lax so an argument the command rejects reaches the command rather than
    /// being refused by the parser first.
    /// </summary>
    public static CommandApp DocsInit() => Build(strictParsing: false, null, null, DocsInitBranch);

    /// <summary>
    /// The council <c>review gates</c> boundary: the <c>review</c> branch and its single
    /// <c>gates</c> command, stricter than the product's own entry point so an option the command
    /// does not declare fails the case instead of being ignored.
    /// </summary>
    public static CommandApp ReviewGates(Action<IServiceCollection>? configure = null, IAnsiConsole? console = null) =>
        Build(strictParsing: true, configure, console, ReviewGatesBranch);

    /// <summary>
    /// The council <c>review verdict</c> boundary: the <c>review</c> branch and its single
    /// <c>verdict</c> command, strict for the same reason as <see cref="ReviewGates"/>.
    /// </summary>
    public static CommandApp ReviewVerdict(Action<IServiceCollection>? configure = null, IAnsiConsole? console = null) =>
        Build(strictParsing: true, configure, console, ReviewVerdictBranch);

    /// <summary>
    /// The <c>review catalogue</c> boundary: the <c>review</c> branch and its single
    /// <c>catalogue</c> command, strict for the same reason as <see cref="ReviewGates"/>.
    /// </summary>
    public static CommandApp ReviewCatalogue(Action<IServiceCollection>? configure = null, IAnsiConsole? console = null) =>
        Build(strictParsing: true, configure, console, ReviewCatalogueBranch);

    /// <summary>
    /// The <c>review suppressions</c> boundary: the <c>review</c> branch and its single
    /// <c>suppressions</c> command, strict for the same reason as <see cref="ReviewGates"/>.
    /// </summary>
    public static CommandApp ReviewSuppressions() => Build(strictParsing: true, null, null, ReviewSuppressionsBranch);

    /// <summary>
    /// The <c>review rules</c> boundary: the <c>review</c> branch and its single <c>rules</c> command, strict for the
    /// same reason as <see cref="ReviewGates"/>.
    /// </summary>
    public static CommandApp ReviewRules(Action<IServiceCollection>? configure = null, IAnsiConsole? console = null) =>
        Build(strictParsing: true, configure, console, ReviewRulesBranch);

    /// <summary>The <c>review test-proof</c> and <c>review skeptic</c> boundary, strict for the same reason as <see cref="ReviewGates"/>.</summary>
    public static CommandApp ReviewSkeptic(Action<IServiceCollection>? configure = null, IAnsiConsole? console = null) =>
        Build(strictParsing: true, configure, console, ReviewSkepticBranch);

    /// <summary>The <c>arbiter tune</c> boundary: the <c>arbiter</c> branch with its single <c>tune</c> command.</summary>
    public static CommandApp ArbiterTune() => Build(strictParsing: true, null, null, ArbiterTuneBranch);

    /// <summary>
    /// The <c>docs standards migrate</c> boundary: the <c>docs</c> branch with the standards
    /// migration command, strict so an option the command does not declare fails the case.
    /// </summary>
    public static CommandApp DocsStandardsMigrate() =>
        Build(strictParsing: true, null, null, DocsStandardsMigrateBranch);

    /// <summary>
    /// The <c>docs standards diff</c> boundary, strict for the same reason as
    /// <see cref="DocsStandardsMigrate"/>.
    /// </summary>
    public static CommandApp DocsStandardsDiff() =>
        Build(strictParsing: true, null, null, DocsStandardsDiffBranch);

    /// <summary>
    /// Both branches at once, strict: <c>docs init</c> and the council <c>review gates</c> in one
    /// app, which is what a case needs when it scaffolds a repository and then gates it.
    /// </summary>
    public static CommandApp DocsInitWithReviewGates() =>
        Build(strictParsing: true, null, null, DocsInitBranch, ReviewGatesBranch);

    /// <summary>
    /// The one place a command app is assembled: the application name, whether parsing is strict,
    /// and the branches to register.
    /// </summary>
    private static CommandApp Build(bool strictParsing, Action<IServiceCollection>? configure, IAnsiConsole? console, params Action<IConfigurator>[] branches)
    {
        ServiceCollection services = [];
        configure?.Invoke(services);
        services.AddSingleton<IMcpDeclarationReader, McpDeclarationReader>();
        _ = services.AddWeaveApplication();
        services.TryAddSingleton<IRepositoryToolSettings, ConfigFileToolSettings>();
        CommandApp app = new(new ServiceCollectionTypeRegistrar(services));
        app.Configure(config =>
        {
            config.SetApplicationName(ApplicationName);

            if (console is not null)
                config.ConfigureConsole(console);

            if (strictParsing)
                config.UseStrictParsing();

            foreach (Action<IConfigurator> branch in branches)
                branch(config);
        });

        return app;
    }

    private static void DocsInitBranch(IConfigurator config) =>
        config.AddBranch("docs", docs => { docs.AddCommand<DocsInitCommand>("init"); });

    private static void DocsStandardsMigrateBranch(IConfigurator config) =>
        config.AddBranch("docs", docs => docs.AddBranch(
            "standards",
            standards => standards.AddCommand<DocsStandardsMigrateCommand>("migrate")));

    private static void DocsStandardsDiffBranch(IConfigurator config) =>
        config.AddBranch("docs", docs => docs.AddBranch(
            "standards",
            standards => standards.AddCommand<DocsStandardsDiffCommand>("diff")));

    private static void ReviewGatesBranch(IConfigurator config) =>
        config.AddBranch("review", review => { review.AddCommand<ReviewGatesCommand>("gates"); });

    private static void ReviewVerdictBranch(IConfigurator config) =>
        config.AddBranch("review", review =>
        {
            review.AddCommand<ReviewVerdictCommand>("verdict")
                .WithDescription(ReviewVerdictCommand.Description);
        });

    private static void ReviewCatalogueBranch(IConfigurator config) =>
        config.AddBranch("review", review => { review.AddCommand<ReviewCatalogueCommand>("catalogue"); });

    private static void ReviewRulesBranch(IConfigurator config) =>
        config.AddBranch("review", review => { review.AddCommand<ReviewRulesCommand>("rules"); });

    private static void ReviewSkepticBranch(IConfigurator config) =>
        config.AddBranch("review", review =>
        {
            review.AddCommand<ReviewTestProofCommand>("test-proof");
            review.AddBranch("skeptic", skeptic =>
            {
                skeptic.AddCommand<ReviewSkepticCheckCommand>("check");
                skeptic.AddCommand<ReviewSkepticStartCommand>("start");
                skeptic.AddCommand<ReviewSkepticNextCommand>("next");
                skeptic.AddCommand<ReviewSkepticToolsCommand>("tools");
            });
        });

    private static void ArbiterTuneBranch(IConfigurator config) =>
        config.AddBranch("arbiter", arbiter => { arbiter.AddCommand<ArbiterTuneCommand>("tune"); });

    private static void ReviewSuppressionsBranch(IConfigurator config) =>
        config.AddBranch("review", review => { review.AddCommand<ReviewSuppressionsCommand>("suppressions"); });

    /// <summary><see cref="DocsInit()"/> over a container whose first registrations the test chooses.</summary>
    /// <param name="configure">Registers the seams the case replaces.</param>
    /// <param name="console">The console the app and its commands write to.</param>
    public static CommandApp DocsInit(Action<IServiceCollection> configure, IAnsiConsole console) =>
        Build(strictParsing: false, configure, console, DocsInitBranch);

    /// <summary><see cref="DocsStandardsMigrate()"/> over a container whose first registrations the test chooses.</summary>
    /// <param name="configure">Registers the seams the case replaces.</param>
    /// <param name="console">The console the app and its commands write to.</param>
    public static CommandApp DocsStandardsMigrate(Action<IServiceCollection> configure, IAnsiConsole console) =>
        Build(strictParsing: true, configure, console, DocsStandardsMigrateBranch);

    /// <summary><see cref="DocsStandardsDiff()"/> over a container whose first registrations the test chooses.</summary>
    /// <param name="configure">Registers the seams the case replaces.</param>
    /// <param name="console">The console the app and its commands write to.</param>
    public static CommandApp DocsStandardsDiff(Action<IServiceCollection> configure, IAnsiConsole console) =>
        Build(strictParsing: true, configure, console, DocsStandardsDiffBranch);
}
