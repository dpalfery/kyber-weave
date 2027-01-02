using System.Net;
using System.Text.Json;
using KyberDash.Contracts.Repositories;
using KyberDash.Data.Collector;

namespace KyberDash.Data.LocalModels;

/// <summary>
/// Reads the context size each model is loaded with from a running LM Studio. Any failure is "no size", and it is
/// remembered for <see cref="AnswerLifetime"/> like an answer, so a server that is off does not slow each batch.
/// </summary>
public class LmStudioLoadedModels : ILoadedModelSizes, IDisposable
{
    /// <summary>Time allowed for one whole request, body included.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(1);

    /// <summary>How long an answer, or a failure, is used before the server is asked again.</summary>
    public static readonly TimeSpan AnswerLifetime = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Farthest a turn may be from now for the current size to be used. Before that the model may have been loaded
    /// differently; a turn farther ahead was dated by a wrong clock.
    /// </summary>
    public static readonly TimeSpan LiveTurnAge = TimeSpan.FromMinutes(5);

    /// <summary>Largest answer that is read.</summary>
    public const int MaxAnswerBytes = 4 * 1024 * 1024;

    private const string ModelListPath = "/api/v1/models";
    private const string OlderModelListPath = "/api/v0/models";
    private const string SizeSource = "lm-studio:loaded_instances.config.context_length";
    private const string OlderSizeSource = "lm-studio:loaded_context_length";

    private readonly HttpClient client;
    private readonly Uri server;
    private readonly TimeProvider time;
    private readonly Lock gate = new();
    private IReadOnlyList<LoadedModel> loaded = [];
    private DateTimeOffset? askedAt;

    /// <summary>Initializes a reader of one LM Studio server.</summary>
    /// <param name="address">Server address, http or https. Only its scheme, host and port are used.</param>
    /// <param name="time">Clock that ages the remembered answer.</param>
    /// <param name="handler">
    /// Network seam for tests; this instance disposes it, and its own proxy and redirect settings apply. When omitted,
    /// the network is used without a proxy or redirects.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="address"/> is not an absolute http or https address.</exception>
    public LmStudioLoadedModels(Uri address, TimeProvider time, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(time);
        if (!address.IsAbsoluteUri || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("The LM Studio address must be an absolute http or https address.", nameof(address));
        }

        client = handler is null ? CreateDirectClient() : new HttpClient(handler, disposeHandler: true);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.MaxResponseContentBufferSize = MaxAnswerBytes;
        server = new UriBuilder(address.Scheme, address.Host, address.Port).Uri;
        this.time = time;
    }

    /// <inheritdoc />
    public CollectedContextWindow? Find(string modelId, DateTimeOffset usedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);

        DateTimeOffset now = time.GetUtcNow();
        if ((now - usedAt).Duration() > LiveTurnAge)
        {
            return null;
        }

        IReadOnlyList<LoadedModel> models = LoadedAt(now);
        List<LoadedModel> instances = [.. models.Where(model => string.Equals(model.InstanceId, modelId, StringComparison.Ordinal))];
        return OnlySize(instances.Count > 0
            ? instances
            : models.Where(model => string.Equals(model.Key, modelId, StringComparison.Ordinal)));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the connection to the server.</summary>
    /// <param name="disposing">Whether the call comes from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            client.Dispose();
        }
    }

    /// <summary>Creates the network transport used when none is given: it goes to the one address and nowhere else.</summary>
    internal static SocketsHttpHandler CreateTransport() => new() { AllowAutoRedirect = false, UseProxy = false };

    private static HttpClient CreateDirectClient()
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

    /// <summary>The one size all the given copies share. A copy whose size cannot be read counts as another size.</summary>
    private static CollectedContextWindow? OnlySize(IEnumerable<LoadedModel> models)
    {
        List<CollectedContextWindow?> sizes = [.. models.Select(static model => model.Size).Distinct()];
        return sizes.Count == 1 ? sizes[0] : null;
    }

    private IReadOnlyList<LoadedModel> LoadedAt(DateTimeOffset now)
    {
        lock (gate)
        {
            if (askedAt is not DateTimeOffset asked || (now - asked).Duration() >= AnswerLifetime)
            {
                loaded = Ask();
                askedAt = now;
            }

            return loaded;
        }
    }

    private IReadOnlyList<LoadedModel> Ask()
    {
        try
        {
            (HttpStatusCode status, IReadOnlyList<LoadedModel> models) = Read(ModelListPath, ReadModels);
            return status == HttpStatusCode.NotFound ? Read(OlderModelListPath, ReadOlderModels).Models : models;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidOperationException)
        {
            // InvalidOperationException covers a reader disposed during the call and text that is not valid Unicode.
            return [];
        }
    }

    private (HttpStatusCode Status, IReadOnlyList<LoadedModel> Models) Read(
        string path,
        Func<JsonElement, IEnumerable<LoadedModel>> read)
    {
        using CancellationTokenSource limit = new(RequestTimeout, time);
        using HttpRequestMessage request = new(HttpMethod.Get, new Uri(server, path));
        using HttpResponseMessage response = client.Send(request, limit.Token);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            return (response.StatusCode, []);
        }

        using Stream body = response.Content.ReadAsStream();
        using JsonDocument document = JsonDocument.Parse(body);
        return (response.StatusCode, [.. read(document.RootElement)]);
    }

    private static IEnumerable<LoadedModel> ReadModels(JsonElement root) =>
        from model in Items(root, "models")
        from instance in Items(model, "loaded_instances")
        select new LoadedModel(
            ReadText(model, "key"),
            ReadText(instance, "id"),
            ReadSize(Member(instance, "config"), "context_length", SizeSource));

    private static IEnumerable<LoadedModel> ReadOlderModels(JsonElement root) =>
        from model in Items(root, "data")
        where string.Equals(ReadText(model, "state"), "loaded", StringComparison.Ordinal)
        select new LoadedModel(Key: null, ReadText(model, "id"), ReadSize(model, "loaded_context_length", OlderSizeSource));

    private static JsonElement Member(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) ? value : default;

    private static IEnumerable<JsonElement> Items(JsonElement element, string name)
    {
        JsonElement list = Member(element, name);
        return list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];
    }

    private static string? ReadText(JsonElement element, string name)
    {
        JsonElement value = Member(element, name);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static CollectedContextWindow? ReadSize(JsonElement element, string name, string source)
    {
        JsonElement value = Member(element, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long tokens)
            ? CollectedContextWindow.From(tokens, source)
            : null;
    }

    private record LoadedModel(string? Key, string? InstanceId, CollectedContextWindow? Size);
}
