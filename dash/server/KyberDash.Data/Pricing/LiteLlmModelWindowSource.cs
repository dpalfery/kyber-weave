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
        handler ??= Transport = new SocketsHttpHandler { AllowAutoRedirect = false };
        client = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = MaxDocumentBytes,
        };
    }

    /// <summary>
    /// Network transport used when none was given, or <see langword="null"/>. It follows no redirect away from the one address.
    /// </summary>
    internal SocketsHttpHandler? Transport { get; }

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
            Transport?.Dispose();
        }
    }

    private static ModelWindowDownload Failed(ModelWindowFetchFailure failure) => new(failure);
}
