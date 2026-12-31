using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using TimeGuard.App.Core.Services;

namespace TimeGuard.App.Services;

/// <summary>
/// Streams the update installer to a .part file next to the destination, reports
/// progress, enforces a size limit and follows only HTTPS redirects within the
/// trusted GitHub release hosts. The caller verifies the SHA-256 before installation.
/// </summary>
public sealed class HttpUpdateDownloader : IUpdateDownloader
{
    private const int BufferSize = 64 * 1024;
    private const int MaxRedirects = 5;
    private const long MaxDownloadBytes = 512L * 1024 * 1024;
    private const string RepositoryAssetPrefix =
        "/TimeGuardOSS/TimeGuard/releases/download/";

    private static readonly string[] RedirectHosts =
    [
        "github.com",
        "release-assets.githubusercontent.com",
        "objects.githubusercontent.com",
    ];

    private readonly HttpClient _httpClient;
    private readonly string _userAgent;

    public HttpUpdateDownloader(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        var version = typeof(HttpUpdateDownloader).Assembly.GetName().Version;
        _userAgent = version is null ? "TimeGuardApp" : $"TimeGuardApp/{version.Major}.{version.Minor}.{version.Build}";
    }

    public async Task DownloadAsync(
        UpdateDownloadRequest request,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var initialUri = ParseAllowedAssetUri(request.Url);
        var maxBytes = request.SizeBytes is > 0 ? request.SizeBytes.Value : MaxDownloadBytes;
        if (maxBytes > MaxDownloadBytes)
        {
            throw new InvalidOperationException("The update file exceeds the allowed size limit.");
        }

        var partialPath = destination + ".part";
        try
        {
            using var response = await SendAsync(initialUri, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"The update server returned HTTP {(int)response.StatusCode}.");
            }

            var contentLength = response.Content.Headers.ContentLength;
            if (contentLength is { } declared && declared > maxBytes)
            {
                throw new InvalidOperationException("The update file is larger than expected.");
            }

            await using var input = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var output = new FileStream(
                partialPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var buffer = new byte[BufferSize];
            long total = 0;
            var totalBytes = request.SizeBytes is > 0 ? request.SizeBytes : contentLength;
            while (true)
            {
                var read = await input
                    .ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > maxBytes)
                {
                    throw new InvalidOperationException("The update file is larger than expected.");
                }

                await output
                    .WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                    .ConfigureAwait(false);
                progress?.Report(new UpdateDownloadProgress(total, totalBytes));
            }

            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            output.Close();
            File.Move(partialPath, destination, overwrite: true);
        }
        catch
        {
            TryDelete(partialPath);
            throw;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(
        Uri initialUri,
        CancellationToken cancellationToken)
    {
        var current = initialUri;
        for (var redirects = 0; ; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);

            var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!IsRedirect(response.StatusCode))
            {
                var finalUri = response.RequestMessage?.RequestUri ?? current;
                if (!IsAllowedRedirectUri(finalUri))
                {
                    response.Dispose();
                    throw new InvalidOperationException(
                        "The update download redirected to an untrusted host.");
                }

                return response;
            }

            using (response)
            {
                if (redirects >= MaxRedirects)
                {
                    throw new InvalidOperationException("The update download redirected too many times.");
                }

                var location = response.Headers.Location
                               ?? throw new InvalidOperationException(
                                   "The update download received a redirect without a destination.");
                var next = location.IsAbsoluteUri ? location : new Uri(current, location);
                if (!IsAllowedRedirectUri(next))
                {
                    throw new InvalidOperationException(
                        "The update download redirected to an untrusted host.");
                }

                current = next;
            }
        }
    }

    private static Uri ParseAllowedAssetUri(string url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || !IsAllowedReleaseAssetUri(uri))
        {
            throw new InvalidOperationException("The update download URL is not allowed.");
        }

        return uri;
    }

    private static bool IsAllowedReleaseAssetUri(Uri uri) =>
        IsSecureUri(uri)
        && string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.StartsWith(RepositoryAssetPrefix, StringComparison.Ordinal)
        && uri.AbsolutePath.Length > RepositoryAssetPrefix.Length;

    private static bool IsAllowedRedirectUri(Uri uri)
    {
        if (!IsSecureUri(uri))
        {
            return false;
        }

        if (IsAllowedReleaseAssetUri(uri))
        {
            return true;
        }

        foreach (var host in RedirectHosts)
        {
            if (string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSecureUri(Uri uri) =>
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

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // The original download error is more important than cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // The original download error is more important than cleanup.
        }
    }
}
