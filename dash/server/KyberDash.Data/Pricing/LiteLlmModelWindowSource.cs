using KyberDash.Contracts.Repositories;
using KyberDash.Domain;

namespace KyberDash.Data.Pricing;

/// <summary>Downloads LiteLLM's public model list from its one fixed address.</summary>
public class LiteLlmModelWindowSource : IModelWindowSource, IDisposable
{
    /// <summary>The only address ever asked.</summary>
    public static readonly Uri ListAddress =
        new("https://raw.githubusercontent.com/BerriAI/litellm/main/model_prices_and_context_window.json");

    /// <summary>Longest the whole download may take.</summary>
    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Largest document read. The list had about 3 MB in January 2027.</summary>
    public const int MaxDocumentBytes = 32 * 1024 * 1024;

    private readonly HttpClient client;
    private readonly TimeProvider time;

    /// <summary>Creates the source.</summary>
    /// <param name="time">Clock the time limit runs on.</param>
    /// <param name="handler">Transport to use instead of the network; the caller keeps it.</param>
    public LiteLlmModelWindowSource(TimeProvider time, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        this.time = time;
        client = handler is null ? CreateClient() : new HttpClient(handler, disposeHandler: false);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.MaxResponseContentBufferSize = MaxDocumentBytes;
    }

    /// <inheritdoc />
    public async Task<ModelWindowDownload> FetchAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(DownloadTimeout, time);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        try
        {
            byte[] document = await client.GetByteArrayAsync(ListAddress, either.Token).ConfigureAwait(false);
            return ModelWindowList.Parse(document) is { } entries
                ? new ModelWindowDownload(entries)
                : Failed(ModelWindowFetchFailure.Unusable);
        }
        catch (HttpRequestException exception)
        {
            return Failed(exception.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded
                ? ModelWindowFetchFailure.TooLarge
                : ModelWindowFetchFailure.Unreachable);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            return Failed(ModelWindowFetchFailure.Unreachable);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(limit.IsCancellationRequested ? ModelWindowFetchFailure.TimedOut : ModelWindowFetchFailure.Unreachable);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the connection.</summary>
    /// <param name="disposing">Whether the call comes from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            client.Dispose();
        }
    }

    private static ModelWindowDownload Failed(ModelWindowFetchFailure failure) => new([], failure);

    /// <summary>Creates the network transport used when none is given: it follows no redirect away from the one address.</summary>
    internal static SocketsHttpHandler CreateTransport() => new() { AllowAutoRedirect = false };

    private static HttpClient CreateClient()
    {
        SocketsHttpHandler? direct = CreateTransport();
        try
        {
            HttpClient created = new(direct, disposeHandler: true);
            direct = null;
            return created;
        }
        finally
        {
            direct?.Dispose();
        }
    }
}
