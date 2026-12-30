using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Arbiter;
using KyberWeave.Core.Arbiter.Credentials;
using KyberWeave.Core.Arbiter.Rules;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Diagnostics;
using KyberWeave.Data.Arbiter;
using KyberWeave.Tests.Fakes;
using Xunit;

namespace KyberWeave.Tests.Arbiter;

/// <summary>
/// Contract for task 1.8 (key resolution): the <c>TYPESAFE_API_KEY</c> origin binding, the per-user provider override
/// and its diagnostics, and the no-leak guarantee. The per-OS stores are in <c>ArbiterCredentialStoreArgvTests</c>.
/// </summary>
public sealed class ArbiterKeyResolutionTests
{
    private const string SentinelKey = "TS-SENTINEL-KEY-9f8e7d6c5b4a";

    private static readonly string[] ForeignOrigin = ["https://other.example.com"];

    private static readonly string[] TypeSafeOrigin = ["https://api.typesafe.ai"];

    private readonly InMemoryArbiterState _state = new();

    private static Func<string, string?> EnvReader(string? value) =>
        (string name) => string.Equals(name, ArbiterKeyResolver.EnvVarName, StringComparison.Ordinal) ? value : null;

    [Fact]
    public async Task EnvKeyServesTypeSafeOriginWithoutTouchingStore()
    {
        FakeCredentialStore store = new() { DefaultKey = "store-key" };

        string? resolved = await ArbiterKeyResolver.ResolveAsync(
            "https://api.typesafe.ai/v1",
            store,
            EnvReader(SentinelKey));

        Assert.Equal(SentinelKey, resolved);
        Assert.Empty(store.Reads);
    }

    [Fact]
    public async Task EnvKeyIgnoredForForeignOrigin()
    {
        FakeCredentialStore store = new() { DefaultKey = "store-key" };

        string? resolved = await ArbiterKeyResolver.ResolveAsync(
            "https://other.example.com/v1",
            store,
            EnvReader(SentinelKey));

        Assert.Equal("store-key", resolved);
        Assert.Equal(ForeignOrigin, store.Reads);
    }

    [Theory]
    [InlineData("https://proxy.example.com/v1", "https://proxy.example.com/v1", SentinelKey)]
    [InlineData("https://proxy.example.com/v1", "https://elsewhere.example.com/v1", "store-key")]
    public async Task EnvKeyHonoredOnlyForUserOverrideOrigin(string endpoint, string userEndpoint, string expected)
    {
        FakeCredentialStore store = new() { DefaultKey = "store-key" };

        string? resolved = await ArbiterKeyResolver.ResolveAsync(endpoint, store, EnvReader(SentinelKey), userEndpoint);

        Assert.Equal(expected, resolved);
    }

    [Fact]
    public async Task StoreEntryServesWhenEnvAbsent()
    {
        FakeCredentialStore store = new() { DefaultKey = "store-key" };

        string? resolved = await ArbiterKeyResolver.ResolveAsync(
            "https://api.typesafe.ai/v1",
            store,
            EnvReader(null));

        Assert.Equal("store-key", resolved);
        Assert.Equal(TypeSafeOrigin, store.Reads);
    }

    [Fact]
    public async Task AbsentEnvAndStoreResolvesNoKey()
    {
        FakeCredentialStore store = new();

        string? resolved = await ArbiterKeyResolver.ResolveAsync(
            "https://api.typesafe.ai/v1",
            store,
            EnvReader(null));

        Assert.Null(resolved);
    }

    [Theory]
    [InlineData("http://localhost:11434/v1")]
    [InlineData("http://127.0.0.1:11434/v1")]
    public async Task LoopbackEndpointNeedsNoKey(string endpoint)
    {
        FakeCredentialStore store = new() { DefaultKey = "store-key" };
        bool envRead = false;
        Func<string, string?> env = (string name) =>
        {
            envRead = true;
            return SentinelKey;
        };

        string? resolved = await ArbiterKeyResolver.ResolveAsync(endpoint, store, env);

        Assert.Null(resolved);
        Assert.Empty(store.Reads);
        Assert.False(envRead);
    }

    [Theory]
    // A hostname that merely begins "127." is not loopback. Reading it as loopback would
    // suppress the key for an endpoint the user's key must never reach.
    [InlineData("https://127.0.0.1.evil.com/v1")]
    [InlineData("https://127.0.evil/v1")]
    [InlineData("https://127.1.2.3.4.5/v1")]
    [InlineData("https://localhost.evil.com/v1")]
    public async Task LookalikeLoopbackEndpointStillResolvesTheKey(string endpoint)
    {
        FakeCredentialStore store = new() { DefaultKey = SentinelKey };

        string? resolved = await ArbiterKeyResolver.ResolveAsync(endpoint, store, EnvReader(SentinelKey));

        Assert.Equal(SentinelKey, resolved);
    }

    [Theory]
    [InlineData("http://openrouter.ai/api/v1")]
    [InlineData("HTTP://proxy.example.com:8080/v1")]
    [InlineData("http://127.0.0.1.evil.com/v1")]
    public async Task PlainHttpEndpointTheUserNamedIsSentNoKey(string endpoint)
    {
        FakeCredentialStore store = new() { DefaultKey = SentinelKey };

        string? resolved = await ArbiterKeyResolver.ResolveAsync(endpoint, store, EnvReader(SentinelKey), endpoint);

        Assert.Null(resolved);
        Assert.Empty(store.Reads);
    }

    [Fact]
    public void TheUserSettingsFake_DoesNotCarryANamedEndpointToAnotherHome()
    {
        const string endpoint = "https://openrouter.ai/api/v1";
        FakeArbiterUserSettings settings = new()
        {
            Override = (repository, home) => home == "/kw/a" ? repository with { Endpoint = endpoint } : repository,
        };
        ArbiterProviderConfig typeSafe = new(ArbiterProviderKind.Systemone, "https://api.typesafe.ai/v1", "nimble", 5000);

        Assert.True(settings.Resolve(typeSafe, "/kw/a").EndpointOverridden);
        Assert.False(settings.Resolve(typeSafe with { Endpoint = endpoint }, "/kw/b").EndpointOverridden);
    }

    [Theory]
    // `localhost.` is the absolute spelling of `localhost` and names the same interface.
    // RuleValidator asks the same helper, so a spelling one accepts and the other refuses
    // is a configuration the validator permits and the key resolver then withholds a key
    // from, which is the disagreement this rules out.
    [InlineData("http://localhost.:11434/v1")]
    [InlineData("http://LOCALHOST.:11434/v1")]
    [InlineData("http://localhost:11434/v1")]
    [InlineData("http://LocalHost:11434/v1")]
    [InlineData("http://127.0.0.1:11434/v1")]
    [InlineData("http://127.1.2.3:11434/v1")]
    [InlineData("http://[::1]:11434/v1")]
    [InlineData("http://[0:0:0:0:0:0:0:1]:11434/v1")]
    public void GenuineLoopbackEndpointNeedsNoKey(string endpoint)
    {
        Assert.True(ArbiterKeyResolver.IsLoopbackEndpoint(endpoint));
    }

    [Fact]
    public void UserOverrideProviderOnlyReplacesFieldByField()
    {
        string home = ArbiterTestRoots.Under("home");
        _state.Files.CreateDirectory(Path.Combine(home, ".config", "kyber-weave"));
        _state.Files.WriteAllText(ArbiterUserSettings.GetPath(home), "provider:\n  model: nimble\n");

        ArbiterProviderConfig merged = new FileArbiterUserSettings(_state.Files).ApplyTo(ArbiterProviderConfig.DefaultNone, home);

        Assert.Equal("nimble", merged.Model);
        Assert.Equal(ArbiterProviderConfig.DefaultNone.Kind, merged.Kind);
        Assert.Equal(ArbiterProviderConfig.DefaultNone.Endpoint, merged.Endpoint);
        Assert.Equal(ArbiterProviderConfig.DefaultNone.TimeoutMs, merged.TimeoutMs);
    }

    [Fact]
    public void UserOverrideExtraKeyRaisesConfig009()
    {
        string home = ArbiterTestRoots.Under("home");
        _state.Files.CreateDirectory(Path.Combine(home, ".config", "kyber-weave"));
        _state.Files.WriteAllText(ArbiterUserSettings.GetPath(home), "provider:\n  model: nimble\nextra: 1\n");

        YamlDotNet.Core.YamlException exception = Assert.Throws<YamlDotNet.Core.YamlException>(
            () => new FileArbiterUserSettings(_state.Files).ApplyTo(ArbiterProviderConfig.DefaultNone, home));

        Assert.Contains("KW-ARB-CONFIG-009", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(SentinelKey, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UserOverrideMalformedNamesFileWithConfig001()
    {
        string home = ArbiterTestRoots.Under("home");
        _state.Files.CreateDirectory(Path.Combine(home, ".config", "kyber-weave"));
        string path = ArbiterUserSettings.GetPath(home);
        _state.Files.WriteAllText(path, "provider: [unclosed\n");

        YamlDotNet.Core.YamlException exception = Assert.Throws<YamlDotNet.Core.YamlException>(
            () => new FileArbiterUserSettings(_state.Files).ApplyTo(ArbiterProviderConfig.DefaultNone, home));

        Assert.Contains("KW-ARB-CONFIG-001", exception.Message, StringComparison.Ordinal);
        Assert.Contains(path, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingUserOverrideKeepsRepository()
    {
        string home = ArbiterTestRoots.Under("home");

        Assert.Equal(
            Path.Combine(home, ".config", "kyber-weave", "arbiter.yml"),
            ArbiterUserSettings.GetPath(home));
        Assert.Equal(
            ArbiterProviderConfig.DefaultNone,
            new FileArbiterUserSettings(_state.Files).ApplyTo(ArbiterProviderConfig.DefaultNone, home));
    }

    [Fact]
    public async Task SentinelKeyLeaksIntoNoSurface()
    {
        FakeCredentialProcessRunner macRunner = new();
        MacKeychainCredentialStore mac = new(macRunner);
        await mac.WriteAsync("https://api.typesafe.ai", SentinelKey);
        FakeCredentialProcessRunner linuxRunner = new();
        SecretServiceCredentialStore linux = new(linuxRunner);
        await linux.WriteAsync("https://api.typesafe.ai", SentinelKey);
        WindowsCredentialStore windows = new();

        Assert.DoesNotContain(SentinelKey, mac.ToString() ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(SentinelKey, linux.ToString() ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(SentinelKey, windows.ToString() ?? string.Empty, StringComparison.Ordinal);

        FakeCredentialStore store = new() { DefaultKey = "store-key" };
        ArgumentException validationFailure = await Assert.ThrowsAsync<ArgumentException>(
            () => ArbiterKeyResolver.ResolveAsync(string.Empty, store, EnvReader(SentinelKey)));
        Assert.DoesNotContain(SentinelKey, validationFailure.Message, StringComparison.Ordinal);

        IReadOnlyList<Diagnostic> diagnostics = RuleValidator.ValidateUserOverride(
            new ArbiterYamlSection { Enabled = true },
            "arbiter.yml");
        foreach (Diagnostic diagnostic in diagnostics)
        {
            Assert.DoesNotContain(SentinelKey, diagnostic.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(SentinelKey, diagnostic.Hint ?? string.Empty, StringComparison.Ordinal);
        }

        foreach (Diagnostic diagnostic in RuleValidator.Validate(ArbiterConfigDefaults.Product))
        {
            Assert.DoesNotContain(SentinelKey, diagnostic.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task KeyService_WithPreResolvedEffectiveProvider_AsyncUsesBindingWithoutReReadingOverride()
    {
        int applyCount = 0;
        FakeArbiterUserSettings userSettings = new()
        {
            Override = (repository, _) =>
            {
                applyCount++;
                return repository;
            },
        };
        FakeCredentialStore store = new();
        FakeProcessEnvironment environment = new(
            homeDirectory: ArbiterTestRoots.Under("home"),
            readVariable: EnvReader(SentinelKey));
        ArbiterKeyService service = new(store, environment, userSettings);
        ArbiterUserProviderResolution effective = new(
            KyberWeaveConfigDefaults.Product.Arbiter.Provider with
            {
                Kind = ArbiterProviderKind.Systemone,
                Endpoint = "https://openrouter.ai/api/v1",
            },
            EndpointOverridden: true);

        string? resolved = await service.ResolveKeyAsync(effective, effective.Provider.Endpoint, CancellationToken.None);
        string? tryResolved = await service.TryResolveKeyAsync(effective, effective.Provider.Endpoint, CancellationToken.None);

        Assert.Equal(SentinelKey, resolved);
        Assert.Equal(SentinelKey, tryResolved);
        Assert.Equal(0, applyCount);
    }

    [Fact]
    public async Task KeyService_Async_OverrideEndpointWithSurroundingWhitespace_HonorsEnvKey()
    {
        string home = ArbiterTestRoots.Under("home");
        _state.Files.CreateDirectory(Path.Combine(home, ".config", "kyber-weave"));
        _state.Files.WriteAllText(
            ArbiterUserSettings.GetPath(home),
            "provider:\n  kind: systemone\n  endpoint: \"https://openrouter.ai/api/v1 \"\n");
        FileArbiterUserSettings userSettings = new(_state.Files);
        FakeCredentialStore store = new();
        FakeProcessEnvironment environment = new(
            homeDirectory: home,
            readVariable: EnvReader(SentinelKey));
        ArbiterKeyService service = new(store, environment, userSettings);
        KyberWeaveConfig config = KyberWeaveConfigDefaults.Product;
        ArbiterUserProviderResolution effective = userSettings.Resolve(config.Arbiter.Provider, home);

        Assert.Equal(SentinelKey, await service.ResolveKeyAsync(config, "https://openrouter.ai/api/v1", CancellationToken.None));
        Assert.Equal(SentinelKey, await service.ResolveKeyAsync(effective, "https://openrouter.ai/api/v1", CancellationToken.None));
        Assert.Equal(SentinelKey, await service.TryResolveKeyAsync(effective, "https://openrouter.ai/api/v1", CancellationToken.None));

        Func<Uri, CancellationToken, Task<string?>> resolver = service.CreateKeyResolverAsync(config);
        Assert.Equal(SentinelKey, await resolver(new Uri("https://openrouter.ai/api/v1"), CancellationToken.None));
    }

    [Fact]
    public async Task KeyService_Async_EndpointTheOverrideDidNotName_DoesNotHonorEnvKey()
    {
        FakeCredentialStore store = new();
        FakeProcessEnvironment environment = new(
            homeDirectory: ArbiterTestRoots.Under("home"),
            readVariable: EnvReader(SentinelKey));
        ArbiterKeyService service = new(store, environment, new FakeArbiterUserSettings());
        ArbiterUserProviderResolution effective = new(
            new ArbiterProviderConfig(ArbiterProviderKind.Systemone, " https://repo.example.com/v1 ", "jev-1.14.0", 3000),
            EndpointOverridden: false);

        string? resolved = await service.TryResolveKeyAsync(effective, "https://repo.example.com/v1", CancellationToken.None);

        Assert.Null(resolved);
    }
}
