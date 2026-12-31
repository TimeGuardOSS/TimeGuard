using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TimeGuard.Core;

namespace TimeGuard.Service.Updates;

/// <summary>
/// Reads stable releases of the fixed public TimeGuard repository and the optional
/// SHA256SUMS asset. Requests are restricted to allow-listed HTTPS URLs and hosts,
/// responses are size-limited, redirects are handled manually and errors are reported
/// only as safe <see cref="UpdateCheckException"/> messages.
/// </summary>
public sealed class GitHubUpdateClient : IUpdateReleaseClient
{
    public const string RepositoryOwner = "TimeGuardOSS";
    public const string RepositoryName = "TimeGuard";
    internal const string ReleasesApiUrl =
        "https://api.github.com/repos/TimeGuardOSS/TimeGuard/releases?per_page=30";
    internal const string ReleaseAssetUrlPrefix =
        "https://github.com/TimeGuardOSS/TimeGuard/releases/download/";
    internal const int MaxRedirects = 5;

    private const string ApiVersion = "2022-11-28";
    private const string AcceptJson = "application/vnd.github+json";

    private static readonly HashSet<string> AllowedRedirectHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "release-assets.githubusercontent.com",
        "objects.githubusercontent.com",
    };

    private readonly HttpClient _httpClient;
    private readonly UpdateOptions _options;
    private readonly ILogger<GitHubUpdateClient>? _logger;
    private readonly string _userAgent;

    public GitHubUpdateClient(
        HttpClient httpClient,
        UpdateOptions options,
        ILogger<GitHubUpdateClient>? logger = null)
        : this(httpClient, options, ServiceVersion.Current, logger)
    {
    }

    internal GitHubUpdateClient(
        HttpClient httpClient,
        UpdateOptions options,
        SemanticVersion currentVersion,
        ILogger<GitHubUpdateClient>? logger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        ArgumentNullException.ThrowIfNull(currentVersion);
        _logger = logger;

        _options.Validate();
        _userAgent = $"TimeGuardSvc/{currentVersion}";
    }

    public async Task<UpdateReleaseLookup> GetLatestAsync(
        SemanticVersion currentVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);

        var releasesJson = await GetContentAsync(
            new Uri(ReleasesApiUrl, UriKind.Absolute),
            RequestKind.ReleasesApi,
            cancellationToken).ConfigureAwait(false);
        var releases = ParseReleases(releasesJson);
        var selected = UpdateReleaseSelector.SelectLatest(releases, currentVersion);
        if (selected is null)
        {
            return new UpdateReleaseLookup(selected: null, installerSha256: null);
        }

        ValidateSelectedRelease(selected);
        string? installerSha256 = null;
        if (selected.Installer is not null && selected.ChecksumFile is not null)
        {
            try
            {
                installerSha256 = await FetchChecksumAsync(selected, cancellationToken).ConfigureAwait(false);
            }
            catch (UpdateCheckPolicyException)
            {
                throw;
            }
            catch (UpdateCheckException ex)
            {
                _logger?.LogWarning(
                    ex,
                    "Could not download SHA256SUMS; automatic checksum verification is unavailable.");
                installerSha256 = null;
            }
        }

        return new UpdateReleaseLookup(selected, installerSha256);
    }

    private async Task<string?> FetchChecksumAsync(
        SelectedUpdateRelease selected,
        CancellationToken cancellationToken)
    {
        var installer = selected.Installer
                        ?? throw new InvalidOperationException("Checksum requested without an installer asset.");
        var checksumUrl = new Uri(selected.ChecksumFile!.DownloadUrl, UriKind.Absolute);
        var content = await GetContentAsync(
            checksumUrl,
            RequestKind.ReleaseAsset,
            cancellationToken).ConfigureAwait(false);

        try
        {
            var manifest = Sha256ChecksumManifest.Parse(content);
            if (!manifest.TryGetHash(installer.Name, out var checksum))
            {
                _logger?.LogWarning(
                    "The checksum manifest does not contain a SHA-256 entry for {InstallerName}; " +
                    "automatic checksum verification is unavailable.",
                    installer.Name);
                return null;
            }

            return Sha256Hash.TryNormalize(checksum, out var normalized) ? normalized : null;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            _logger?.LogWarning(
                ex,
                "The SHA256SUMS manifest could not be parsed; automatic checksum verification is unavailable.");
            return null;
        }
    }

    private async Task<string> GetContentAsync(
        Uri initialUri,
        RequestKind kind,
        CancellationToken cancellationToken)
    {
        var currentUri = initialUri;
        if (kind == RequestKind.ReleasesApi)
        {
            if (!string.Equals(currentUri.AbsoluteUri, ReleasesApiUrl, StringComparison.Ordinal))
            {
                throw new UpdateCheckPolicyException("The update releases URL is not allowed.");
            }
        }
        else if (!IsAllowedReleaseAssetUrl(currentUri))
        {
            throw new UpdateCheckPolicyException("The update asset URL is not allowed.");
        }

        var redirects = 0;
        while (true)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_options.RequestTimeout);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
                if (kind == RequestKind.ReleasesApi)
                {
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(AcceptJson));
                    request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", ApiVersion);
                }

                using var response = await _httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                    .ConfigureAwait(false);

                if (IsRedirect(response.StatusCode))
                {
                    if (redirects >= MaxRedirects)
                    {
                        throw new UpdateCheckPolicyException("The update request redirected too many times.");
                    }

                    var location = response.Headers.Location
                                   ?? throw new UpdateCheckPolicyException(
                                       "The update request received a redirect without a destination.");
                    var destination = location.IsAbsoluteUri
                        ? location
                        : new Uri(currentUri, location);
                    if (!IsAllowedRedirectUri(destination))
                    {
                        throw new UpdateCheckPolicyException(
                            "The update request redirected to a host that is not allowed.");
                    }

                    redirects++;
                    currentUri = destination;
                    kind = RequestKind.ReleaseAsset;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new UpdateCheckException(
                        $"GitHub returned HTTP {(int)response.StatusCode} while checking for updates.");
                }

                if (response.Content.Headers.ContentLength is { } contentLength
                    && contentLength > _options.MaxResponseBytes)
                {
                    throw new UpdateCheckException("The update response is too large.");
                }

                return await ReadLimitedAsync(response.Content, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (UpdateCheckException)
            {
                throw;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new UpdateCheckException("The update request timed out.");
            }
            catch (HttpRequestException ex)
            {
                throw new UpdateCheckException(
                    "Could not reach GitHub while checking for updates.",
                    ex);
            }
            catch (IOException ex)
            {
                throw new UpdateCheckException(
                    "Could not read the GitHub update response.",
                    ex);
            }
        }
    }

    private async Task<string> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var maxBytes = _options.MaxResponseBytes;
        var limit = (long)maxBytes + 1;
        using var buffer = new MemoryStream();
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var chunk = new byte[8192];
        while (buffer.Length < limit)
        {
            var toRead = (int)Math.Min(chunk.Length, limit - buffer.Length);
            var read = await stream
                .ReadAsync(chunk.AsMemory(0, toRead), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            buffer.Write(chunk, 0, read);
            if (buffer.Length > maxBytes)
            {
                throw new UpdateCheckException("The update response is too large.");
            }
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static List<UpdateRelease> ParseReleases(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new UpdateCheckException("GitHub returned an empty releases response.");
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new UpdateCheckException("GitHub returned an invalid releases response.");
            }

            var releases = new List<UpdateRelease>();
            foreach (var element in document.RootElement.EnumerateArray())
            {
                releases.Add(ParseRelease(element));
            }

            return releases;
        }
        catch (UpdateCheckException)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new UpdateCheckException("GitHub returned malformed release metadata.", ex);
        }
    }

    private static UpdateRelease ParseRelease(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new UpdateCheckException("GitHub returned malformed release metadata.");
        }

        if (!element.TryGetProperty("tag_name", out var tagElement)
            || tagElement.ValueKind != JsonValueKind.String)
        {
            throw new UpdateCheckException("GitHub returned a release without a valid tag name.");
        }

        var tag = tagElement.GetString();
        if (string.IsNullOrWhiteSpace(tag))
        {
            throw new UpdateCheckException("GitHub returned a release with an empty tag name.");
        }

        var isDraft = ReadOptionalBoolean(element, "draft");
        var isPrerelease = ReadOptionalBoolean(element, "prerelease");
        var pageUrl = ReadOptionalString(element, "html_url");

        var assets = new List<UpdateReleaseAsset>();
        if (element.TryGetProperty("assets", out var assetsElement)
            && assetsElement.ValueKind != JsonValueKind.Null)
        {
            if (assetsElement.ValueKind != JsonValueKind.Array)
            {
                throw new UpdateCheckException("GitHub returned malformed release assets.");
            }

            foreach (var assetElement in assetsElement.EnumerateArray())
            {
                assets.Add(ParseAsset(assetElement));
            }
        }

        return new UpdateRelease
        {
            Tag = tag,
            IsDraft = isDraft,
            IsPrerelease = isPrerelease,
            PageUrl = pageUrl,
            Assets = assets,
        };
    }

    private static UpdateReleaseAsset ParseAsset(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new UpdateCheckException("GitHub returned malformed release asset metadata.");
        }

        if (!element.TryGetProperty("name", out var nameElement)
            || nameElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(nameElement.GetString()))
        {
            throw new UpdateCheckException("GitHub returned a release asset without a name.");
        }

        if (!element.TryGetProperty("browser_download_url", out var urlElement)
            || urlElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(urlElement.GetString()))
        {
            throw new UpdateCheckException("GitHub returned a release asset without a download URL.");
        }

        if (!element.TryGetProperty("size", out var sizeElement)
            || sizeElement.ValueKind != JsonValueKind.Number
            || !sizeElement.TryGetInt64(out var size)
            || size < 0)
        {
            throw new UpdateCheckException("GitHub returned a release asset with an invalid size.");
        }

        return new UpdateReleaseAsset
        {
            Name = nameElement.GetString()!,
            DownloadUrl = urlElement.GetString()!,
            SizeBytes = size,
        };
    }

    private static bool ReadOptionalBoolean(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value)
            || value.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }

        throw new UpdateCheckException($"GitHub returned an invalid value for {propertyName}.");
    }

    private static string? ReadOptionalString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value)
            || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new UpdateCheckException($"GitHub returned an invalid value for {propertyName}.");
        }

        return value.GetString();
    }

    private static void ValidateSelectedRelease(SelectedUpdateRelease selected)
    {
        if (selected.Installer is not null)
        {
            if (!Uri.TryCreate(selected.Installer.DownloadUrl, UriKind.Absolute, out var installerUri)
                || !IsAllowedReleaseAssetUrl(installerUri))
            {
                throw new UpdateCheckPolicyException("The selected update installer URL is not allowed.");
            }

            if (selected.Installer.SizeBytes < 0)
            {
                throw new UpdateCheckPolicyException("The selected update installer size is invalid.");
            }
        }

        if (selected.Installer is not null && selected.ChecksumFile is not null)
        {
            if (!Uri.TryCreate(selected.ChecksumFile.DownloadUrl, UriKind.Absolute, out var checksumUri)
                || !IsAllowedReleaseAssetUrl(checksumUri))
            {
                throw new UpdateCheckPolicyException("The selected update checksum URL is not allowed.");
            }
        }

        if (selected.Release.PageUrl is not null)
        {
            if (!Uri.TryCreate(selected.Release.PageUrl, UriKind.Absolute, out var pageUri)
                || !IsAllowedHttpsUri(pageUri))
            {
                throw new UpdateCheckPolicyException("The selected update release page URL is not allowed.");
            }
        }
    }

    private static bool IsAllowedReleaseAssetUrl(Uri uri)
    {
        if (!IsAllowedHttpsUri(uri)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.StartsWith("/TimeGuardOSS/TimeGuard/releases/download/", StringComparison.Ordinal))
        {
            return false;
        }

        return uri.AbsolutePath.Length > "/TimeGuardOSS/TimeGuard/releases/download/".Length;
    }

    private static bool IsAllowedRedirectUri(Uri uri) =>
        IsAllowedHttpsUri(uri) && AllowedRedirectHosts.Contains(uri.Host);

    private static bool IsAllowedHttpsUri(Uri uri) =>
        uri.IsAbsoluteUri
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(uri.UserInfo)
        && uri.IsDefaultPort;

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Redirect
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private enum RequestKind
    {
        ReleasesApi,
        ReleaseAsset,
    }
}
