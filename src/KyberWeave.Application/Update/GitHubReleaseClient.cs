using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using KyberWeave.Domain.Update;

namespace KyberWeave.Application.Update;

/// <summary>Reads Release metadata and assets over HTTPS, or from a loopback stand-in.</summary>
/// <remarks>
/// Endpoints are resolved once per client through <see cref="ReleaseOrigin"/>. The static
/// <c>LatestApi</c>/<c>ReleasesApi</c>/<c>ReleaseDownloadBase</c> fields remain the github.com
/// values an ordinary install uses, and are what tests assert against.
/// </remarks>
internal sealed class GitHubReleaseClient : IDisposable
{
    internal const string Owner = GitHubReleaseEndpoints.Owner;
    internal const string Repo = GitHubReleaseEndpoints.Repo;

    /// <summary>The largest page the Releases API serves.</summary>
    internal const int ReleasesPerPage = 100;

    /// <summary>How many Releases pages the newest-release scan reads at most.</summary>
    internal const int MaxReleasePages = 10;

    internal static readonly Uri ApiRoot = GitHubReleaseEndpoints.ApiRoot;

    internal static readonly Uri LatestApi = GitHubReleaseEndpoints.LatestApi;

    internal static readonly Uri ReleasesApi = GitHubReleaseEndpoints.ReleasesApi;

    internal static readonly Uri ReleaseDownloadBase = GitHubReleaseEndpoints.ReleaseDownloadBase;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false
    };

    private readonly HttpClient _client;
    private readonly ReleaseOrigin _origin;
    private readonly Uri _latestApi;
    private readonly Uri _releasesApi;

    internal GitHubReleaseClient(
        HttpMessageHandler handler,
        string userAgentVersion,
        Func<string, string?> readEnvironment)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(readEnvironment);

        _origin = ReleaseOrigin.Resolve(readEnvironment);
        _latestApi = new Uri(_origin.ApiRoot, $"repos/{Owner}/{Repo}/releases/latest");
        _releasesApi = new Uri(_origin.ApiRoot, $"repos/{Owner}/{Repo}/releases");

        // The handler outlives one update: a host supplies one for the process, and the service disposes the one it
        // creates per run. Disposing it with this client would break every later update in the same process.
        _client = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
        _client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("kyber-weave", ProductVersion(userAgentVersion)));
        _client.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        string? token = readEnvironment("GITHUB_TOKEN") ?? readEnvironment("GH_TOKEN");
        if (!string.IsNullOrWhiteSpace(token))
            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    internal async Task<string> ResolveLatestStableAsync(CancellationToken cancellationToken = default)
    {
        string json = await GetStringAsync(_latestApi, "the latest stable release", cancellationToken).ConfigureAwait(false);
        GitHubRelease payload;
        try
        {
            payload = JsonSerializer.Deserialize<GitHubRelease>(json, JsonOptions)
                ?? throw new SelfUpdateException("GitHub latest-release response was empty.");
        }
        catch (JsonException ex)
        {
            throw new SelfUpdateException("could not parse the latest GitHub Release response.", ex);
        }

        if (string.IsNullOrWhiteSpace(payload.TagName))
            throw new SelfUpdateException("could not resolve the latest release. Pass a version explicitly.");

        return ReleaseVersion.Normalize(payload.TagName);
    }

    /// <summary>
    /// The highest-versioned non-draft release across every page of the Releases list,
    /// stable or pre-release — what <c>kyber-weave update --release-candidate</c> installs.
    /// </summary>
    /// <remarks>
    /// GitHub lists releases newest-created first, which is not version order: a release
    /// published out of sequence would otherwise shadow a higher one, so every page is read
    /// and the SemVer maximum taken. A short page is the last one, and
    /// <see cref="MaxReleasePages"/> bounds a server that ignores paging. A tag that is not a
    /// release version is skipped rather than allowed to abort the update.
    /// </remarks>
    internal async Task<string> ResolveNewestListedAsync(CancellationToken cancellationToken = default)
    {
        string? newest = null;
        for (int page = 1; page <= MaxReleasePages; page++)
        {
            GitHubRelease[] payload = await ReadReleasesPageAsync(page, cancellationToken).ConfigureAwait(false);
            foreach (GitHubRelease release in payload)
            {
                if (release.Draft || string.IsNullOrWhiteSpace(release.TagName))
                    continue;

                string version;
                try
                {
                    version = ReleaseVersion.Normalize(release.TagName);
                }
                catch (SelfUpdateException)
                {
                    continue;
                }

                if (newest is null || ReleaseVersion.Compare(version, newest) > 0)
                    newest = version;
            }

            if (payload.Length < ReleasesPerPage)
                break;
        }

        return newest
            ?? throw new SelfUpdateException("could not resolve the latest release. Pass a version explicitly.");
    }

    /// <summary>One page of the Releases list, at <see cref="ReleasesPerPage"/> entries per page.</summary>
    internal static Uri ReleasesPage(Uri releasesApi, int page) =>
        new($"{releasesApi.AbsoluteUri}?per_page={ReleasesPerPage}&page={page}");

    /// <summary>Fetches and parses one page of the Releases list; a bad page fails the scan.</summary>
    private async Task<GitHubRelease[]> ReadReleasesPageAsync(int page, CancellationToken cancellationToken)
    {
        string json = await GetStringAsync(ReleasesPage(_releasesApi, page), "the GitHub Releases list", cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<GitHubRelease[]>(json, JsonOptions)
                ?? throw new SelfUpdateException("GitHub Releases list was empty.");
        }
        catch (JsonException ex)
        {
            throw new SelfUpdateException("could not parse the GitHub Releases list.", ex);
        }
    }

    internal Task<string> DownloadChecksumsAsync(string tag, CancellationToken cancellationToken = default)
    {
        Uri uri = AssetUri(_origin, tag, "SHA256SUMS.txt");
        return GetStringAsync(uri, $"SHA256SUMS.txt for {tag}", cancellationToken);
    }

    internal async Task DownloadAssetAsync(
        string tag,
        string archiveName,
        Stream destination,
        CancellationToken cancellationToken = default)
    {
        Uri uri = AssetUri(_origin, tag, archiveName);
        using HttpResponseMessage response = await SendAsync(uri, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new SelfUpdateException(
                $"could not download {archiveName} for {tag}. Does that release exist?");
        }

        EnsureSuccess(response, $"download failed: {uri}");
        using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await stream.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => _client.Dispose();

    internal static void EnsureHttps(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new SelfUpdateException($"refusing non-HTTPS URL: {uri}");
    }

    internal static Uri AssetUri(string tag, string fileName) =>
        AssetUri(ReleaseOrigin.Default, tag, fileName);

    internal static Uri AssetUri(ReleaseOrigin origin, string tag, string fileName)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName.Contains('/', StringComparison.Ordinal) || fileName.Contains('\\', StringComparison.Ordinal))
            throw new SelfUpdateException($"refusing asset name '{fileName}'.");

        Uri uri = new Uri(origin.DownloadRoot, $"{tag}/{fileName}");
        origin.EnsureAllowed(uri, "asset URL");
        return uri;
    }

    private async Task<string> GetStringAsync(Uri uri, string what, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await SendAsync(uri, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new SelfUpdateException($"could not download {what}. Does that release exist?");

        EnsureSuccess(response, $"could not download {what}");
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    // slopwatch-ignore: SW002 CA2000: SendAsync must keep the HttpRequestMessage alive while the ResponseHeadersRead response stream is read; disposing it early would close the download.
    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "Disposing the request before the response is fully read closes the download stream.")]
    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken)
    {
        _origin.EnsureAllowed(uri);
        return await _client
            .SendAsync(
                new HttpRequestMessage(HttpMethod.Get, uri),
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static void EnsureSuccess(HttpResponseMessage response, string failure)
    {
        if (response.IsSuccessStatusCode)
            return;

        int status = (int)response.StatusCode;
        throw new SelfUpdateException($"{failure} (HTTP {status}).");
    }

    private static string ProductVersion(string version)
    {
        try
        {
            string normalized = ReleaseVersion.Normalize(version);
            foreach (char c in normalized)
            {
                if (char.IsAsciiLetterOrDigit(c) || c is '.' or '-')
                    continue;
                return "0.0.0";
            }

            return normalized;
        }
        catch (SelfUpdateException)
        {
            return "0.0.0";
        }
    }

    private sealed class GitHubRelease
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; init; }

        [JsonPropertyName("draft")]
        public bool Draft { get; init; }
    }
}
