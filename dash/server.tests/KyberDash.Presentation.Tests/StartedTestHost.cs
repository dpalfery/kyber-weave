using Microsoft.AspNetCore.Builder;

namespace KyberDash.Presentation.Tests;

/// <summary>Owns a started test application over the real endpoint map, and the mocks behind it.</summary>
internal sealed class StartedTestHost : IAsyncDisposable
{
    private StartedTestHost(WebApplication app, HttpClient client, PresentationBuilder builder)
    {
        App = app;
        Client = client;
        Builder = builder;
    }

    public WebApplication App { get; }

    public HttpClient Client { get; }

    public PresentationBuilder Builder { get; }

    public static async Task<StartedTestHost> StartAsync(Action<PresentationBuilder>? configure = null)
    {
        PresentationBuilder builder = new();
        builder.ApplyCannedResults();
        configure?.Invoke(builder);

        WebApplication app = await PresentationTestHost.StartAsync(builder.AllSubstitutes(), builder.SettingsRuntime);
        return new StartedTestHost(app, PresentationTestHost.CreateClient(app), builder);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
    }
}
