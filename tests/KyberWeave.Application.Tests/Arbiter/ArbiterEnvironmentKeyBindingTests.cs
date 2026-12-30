using KyberWeave.Application.Arbiter;
using KyberWeave.Arbiter.Mcp;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Contracts.Services;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Credentials;
using KyberWeave.Core.Arbiter.Providers;
using KyberWeave.Core.Arbiter.Rules;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Data.Arbiter;
using KyberWeave.Domain.Arbiter;
using KyberWeave.Tests.Arbiter;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KyberWeave.Application.Tests.Arbiter;

/// <summary>
/// The environment key serves a non-TypeSafe endpoint only when the user's own <c>arbiter.yml</c> names it, on the
/// hook, the doctor, the dry run, the docs tools and the serve status. Each test runs the path's own merge over a real
/// override file. <c>arbiter status</c> is covered in <c>ArbiterStatusCommandTests</c> and install in
/// <c>ArbiterInstallServiceSeamsTests</c>.
/// </summary>
public sealed class ArbiterEnvironmentKeyBindingTests : IDisposable
{
    private const string EnvironmentKey = "env-key";
    private const string ForeignEndpoint = "https://openrouter.ai/api/v1";
    private const string ForeignOrigin = "https://openrouter.ai";
    private const string TypeSafeEndpoint = "https://api.typesafe.ai/v1";
    private const string EndpointOverride = $"provider:\n  kind: systemone\n  endpoint: {ForeignEndpoint}\n";
    private const string ModelOnlyOverride = "provider:\n  model: nimble\n";

    private readonly QueuedHandler _transport = new(ArbiterProviderTestSupport.Answer());
    private readonly InMemoryArbiterHost _host;

    public ArbiterEnvironmentKeyBindingTests()
    {
        _host = InMemoryArbiterHost.Create(services =>
            services.AddSingleton<IArbiterHttpHandlers>(new FakeArbiterHttpHandlers(() => _transport)));
        _host.SetVariable(ArbiterKeyResolver.EnvVarName, EnvironmentKey);
    }

    /// <summary>Who names the foreign endpoint, and whether the environment key may serve it.</summary>
    public static TheoryData<string, string?, bool> Bindings => new()
    {
        { TypeSafeEndpoint, EndpointOverride, true },
        { ForeignEndpoint, EndpointOverride, true },
        { ForeignEndpoint, ModelOnlyOverride, false },
        { ForeignEndpoint, null, false },
    };

    public void Dispose()
    {
        _host.Dispose();
        _transport.Dispose();
    }

    [Theory]
    [MemberData(nameof(Bindings))]
    public async Task Hook_SendsTheEnvironmentKeyOnlyToAnEndpointTheUserNamed(
        string repositoryEndpoint, string? userOverride, bool served)
    {
        Arrange(repositoryEndpoint, userOverride);
        ArbiterRule rule = ArbiterProviderTestSupport.Rule();
        rule = rule with
        {
            Ask = rule.Ask! with
            {
                State = new Dictionary<string, string>(StringComparer.Ordinal) { ["delegation"] = "delegation.prompt" },
            },
        };
        KyberWeaveConfig config = ArbiterEvaluatorFixtures.ConfigWith([rule]);
        config = config.WithArbiter(config.Arbiter with { Provider = Provider(repositoryEndpoint) });

        _ = await _host.Engine().DecidePreDispatchAsync(
            "conductor", "dev-medium", "Implement the parser.", config, TestContext.Current.CancellationToken);

        string? sent = Assert.Single(_transport.Authorizations)?.Parameter;
        Assert.Equal(ForeignOrigin, SentOrigin());
        Assert.Equal(served ? EnvironmentKey : null, sent);
        Assert.Equal(served, _host.Credentials.Reads.Count == 0);
    }

    [Theory]
    [MemberData(nameof(Bindings))]
    public async Task Doctor_FindsTheEnvironmentKeyOnlyForAnEndpointTheUserNamed(
        string repositoryEndpoint, string? userOverride, bool served)
    {
        Arrange(repositoryEndpoint, userOverride);
        DiagnosticReport report = new();

        ArbiterDoctorReport result = await _host.Command<ArbiterDoctorService>().InspectAsync(
            _host.WorkingDirectory, null, report, TestContext.Current.CancellationToken);

        ArbiterDoctorLine line = Assert.Single(result.Lines, line => line.Subject == "Key");
        Assert.Equal(served ? ArbiterDoctorStatus.Ok : ArbiterDoctorStatus.Warn, line.Status);
        Assert.Contains(ForeignOrigin, line.Message, StringComparison.Ordinal);
        Assert.Equal(served, report.Items.All(diagnostic => diagnostic.Code != ArbiterKeyResolver.MissingKeyCode));
    }

    [Theory]
    [MemberData(nameof(Bindings))]
    public async Task DryRun_ResolvesTheEnvironmentKeyOnlyForAnEndpointTheUserNamed(
        string repositoryEndpoint, string? userOverride, bool served)
    {
        Arrange(repositoryEndpoint, userOverride);
        DiagnosticReport report = new();
        Assert.True(_host.Get<IArbiterConfigResolver>().TryResolve(
            _host.WorkingDirectory, null, report, out KyberWeaveConfig config, out _));
        Assert.Equal(ForeignEndpoint, config.Arbiter.Provider.Endpoint);

        IArbiterProviderCreation? creation = await _host.Get<IArbiterDryRunService>().CreateProviderAsync(
            config, null, report, TestContext.Current.CancellationToken);
        using IDisposable? provider = creation?.Provider as IDisposable;

        Assert.NotNull(creation);
        Assert.Equal(
            served ? EnvironmentKey : null,
            await creation.KeyResolver(new Uri(config.Arbiter.Provider.Endpoint), TestContext.Current.CancellationToken));
    }

    [Theory]
    [MemberData(nameof(Bindings))]
    public async Task DocsProvider_IsBuiltOnTheEnvironmentKeyOnlyForAnEndpointTheUserNamed(
        string repositoryEndpoint, string? userOverride, bool served)
    {
        Arrange(repositoryEndpoint, userOverride);

        IArbiterProvider? provider = await _host.Get<ConfiguredArbiterProviderFactory>().TryCreateAsync(
            Provider(repositoryEndpoint), _host.HomeDirectory, cancellationToken: TestContext.Current.CancellationToken);
        using IDisposable? owned = provider as IDisposable;

        Assert.Equal(served, provider is not null);
        if (provider is null)
        {
            return;
        }

        _ = await provider.AskStep1Async(
            [ArbiterProviderTestSupport.Rule()],
            ArbiterProviderTestSupport.Facts(),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(EnvironmentKey, Assert.Single(_transport.Authorizations)?.Parameter);
        Assert.Equal(ForeignOrigin, SentOrigin());
    }

    [Fact]
    public async Task DocsProvider_WithAMalformedOverride_RefusesTheEnvironmentKeyToTheRepositorysEndpoint()
    {
        Arrange(ForeignEndpoint, "provider: [unclosed\n");

        IArbiterProvider? provider = await _host.Get<ConfiguredArbiterProviderFactory>().TryCreateAsync(
            Provider(ForeignEndpoint), _host.HomeDirectory, cancellationToken: TestContext.Current.CancellationToken);
        using IDisposable? owned = provider as IDisposable;

        Assert.Null(provider);
        Assert.Equal(ForeignOrigin, Assert.Single(_host.Credentials.Reads));
    }

    [Theory]
    [MemberData(nameof(Bindings))]
    public async Task ServeStatus_FindsTheEnvironmentKeyOnlyForAnEndpointTheUserNamed(
        string repositoryEndpoint, string? userOverride, bool served)
    {
        Arrange(repositoryEndpoint, userOverride);
        IArbiterServeContext context = _host.Command<ArbiterServeContextFactory>()
            .Create(["--repo-root", _host.WorkingDirectory], TextWriter.Null);

        string status = await _host.Tools(context).StatusAsync();

        Assert.Contains($"origin={ForeignOrigin}", status, StringComparison.Ordinal);
        Assert.Equal(served, status.Contains("key: found", StringComparison.Ordinal));
    }

    private string SentOrigin() => Assert.Single(_transport.RequestUris)!.GetLeftPart(UriPartial.Authority);

    private static ArbiterProviderConfig Provider(string endpoint) =>
        new(ArbiterProviderKind.Systemone, endpoint, ArbiterProviderTestSupport.Model, 5000);

    private void Arrange(string repositoryEndpoint, string? userOverride)
    {
        _ = _host.WriteRepoConfig(
            $"""
            arbiter:
              enabled: true
              provider:
                kind: systemone
                endpoint: {repositoryEndpoint}
                model: {ArbiterProviderTestSupport.Model}
            """,
            _host.WorkingDirectory);
        if (userOverride is not null)
        {
            _ = _host.Write(ArbiterUserSettings.GetPath(_host.HomeDirectory), userOverride);
        }
    }
}
