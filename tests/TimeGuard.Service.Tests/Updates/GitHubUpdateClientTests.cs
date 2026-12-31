using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Tests.Enforcement;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Updates;

public sealed class GitHubUpdateClientTests
{
    private const string ReleasesUrl =
        "https://api.github.com/repos/TimeGuardOSS/TimeGuard/releases?per_page=30";
    private const string InstallerUrl =
        "https://github.com/TimeGuardOSS/TimeGuard/releases/download/v3.1.0/TimeGuard-Setup-3.1.0-win-x64.exe";
    private const string ChecksumUrl =
        "https://github.com/TimeGuardOSS/TimeGuard/releases/download/v3.1.0/SHA256SUMS";
    private const string PageUrl =
        "https://github.com/TimeGuardOSS/TimeGuard/releases/tag/v3.1.0";
    private const string ShaUpper =
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string ShaLower =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private sealed record CapturedRequest(
        HttpMethod Method,
        Uri Uri,
        string? UserAgent,
        string? Accept,
        string? ApiVersion);

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        public List<CapturedRequest> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(new CapturedRequest(
                request.Method,
                request.RequestUri!,
                request.Headers.TryGetValues("User-Agent", out var agents)
                    ? string.Join(",", agents)
                    : null,
                request.Headers.Accept.Count > 0 ? request.Headers.Accept.ToString() : null,
                request.Headers.TryGetValues("X-GitHub-Api-Version", out var versions)
                    ? string.Join(",", versions)
                    : null));
            return _handler(request, cancellationToken);
        }
    }

    private sealed class UnknownLengthLargeContent : HttpContent
    {
        private readonly int _length;

        public UnknownLengthLargeContent(int length)
        {
            _length = length;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken)
        {
            var chunk = new byte[1024];
            Array.Fill(chunk, (byte)'a');
            var remaining = _length;
            while (remaining > 0)
            {
                var count = Math.Min(chunk.Length, remaining);
                await stream.WriteAsync(chunk.AsMemory(0, count), cancellationToken);
                remaining -= count;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static HttpResponseMessage JsonResponse(
        string json,
        HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private static HttpResponseMessage TextResponse(
        string text,
        HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new StringContent(text, Encoding.UTF8, "text/plain"),
        };

    private static HttpResponseMessage RedirectResponse(string location) =>
        new(HttpStatusCode.Found)
        {
            Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) },
        };

    private static string ReleaseJson(
        string tag = "v3.1.0",
        bool draft = false,
        bool prerelease = false,
        string installerUrl = InstallerUrl,
        string? checksumUrl = ChecksumUrl,
        string pageUrl = PageUrl,
        string installerName = "TimeGuard-Setup-3.1.0-win-x64.exe")
    {
        var checksumAsset = checksumUrl is null
            ? string.Empty
            : $$"""
                ,
                {
                  "name": "SHA256SUMS",
                  "browser_download_url": "{{checksumUrl}}",
                  "size": 128
                }
                """;
        return $$"""
            [
              {
                "tag_name": "{{tag}}",
                "draft": {{(draft ? "true" : "false")}},
                "prerelease": {{(prerelease ? "true" : "false")}},
                "html_url": "{{pageUrl}}",
                "extra_field": { "ignored": true },
                "assets": [
                  {
                    "name": "{{installerName}}",
                    "browser_download_url": "{{installerUrl}}",
                    "size": 123456
                  }
                  {{checksumAsset}}
                ]
              }
            ]
            """;
    }

    private static (GitHubUpdateClient Client, StubHandler Handler, HttpClient Http) CreateClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler,
        UpdateOptions? options = null,
        RecordingLogger<GitHubUpdateClient>? logger = null,
        string version = "3.0.0")
    {
        var stub = new StubHandler(handler);
        var http = new HttpClient(stub) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GitHubUpdateClient(
            http,
            options ?? new UpdateOptions(),
            SemanticVersion.Parse(version),
            logger);
        return (client, stub, http);
    }

    [Fact]
    public async Task GetLatest_sends_expected_request_headers_and_fetches_checksum()
    {
        var (client, handler, http) = CreateClient((request, _) =>
        {
            if (request.RequestUri!.AbsoluteUri == ReleasesUrl)
            {
                return Task.FromResult(JsonResponse(ReleaseJson()));
            }

            return Task.FromResult(TextResponse($"{ShaUpper}  TimeGuard-Setup-3.1.0-win-x64.exe\n"));
        });
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None);

        Assert.NotNull(lookup.Selected);
        Assert.Equal("3.1.0", lookup.Selected!.Version.ToString());
        Assert.Equal(InstallerUrl, lookup.Selected.Installer!.DownloadUrl);
        Assert.Equal(123456, lookup.Selected.Installer.SizeBytes);
        Assert.Equal(ShaLower, lookup.InstallerSha256);

        Assert.Equal(2, handler.Requests.Count);
        var apiRequest = handler.Requests[0];
        Assert.Equal(HttpMethod.Get, apiRequest.Method);
        Assert.Equal(ReleasesUrl, apiRequest.Uri.AbsoluteUri);
        Assert.Equal("TimeGuardSvc/3.0.0", apiRequest.UserAgent);
        Assert.Contains("application/vnd.github+json", apiRequest.Accept);
        Assert.Equal("2022-11-28", apiRequest.ApiVersion);

        var checksumRequest = handler.Requests[1];
        Assert.Equal(HttpMethod.Get, checksumRequest.Method);
        Assert.Equal(ChecksumUrl, checksumRequest.Uri.AbsoluteUri);
        Assert.Equal("TimeGuardSvc/3.0.0", checksumRequest.UserAgent);
    }

    [Fact]
    public async Task GetLatest_up_to_date_does_not_fetch_checksum()
    {
        var (client, handler, http) = CreateClient((_, _) =>
            Task.FromResult(JsonResponse(ReleaseJson(tag: "v2.9.0", checksumUrl: null))));
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None);

        Assert.Null(lookup.Selected);
        Assert.Null(lookup.InstallerSha256);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReleasesUrl, request.Uri.AbsoluteUri);
    }

    [Fact]
    public async Task GetLatest_ignores_prerelease_and_draft_releases()
    {
        var json = $$"""
            [
              {
                "tag_name": "v3.2.0",
                "draft": true,
                "prerelease": false,
                "html_url": "{{PageUrl}}",
                "assets": [
                  { "name": "TimeGuard-Setup-3.2.0-win-x64.exe", "browser_download_url": "https://github.com/TimeGuardOSS/TimeGuard/releases/download/v3.2.0/TimeGuard-Setup-3.2.0-win-x64.exe", "size": 100 }
                ]
              },
              {
                "tag_name": "v3.3.0-rc.1",
                "draft": false,
                "prerelease": true,
                "html_url": "{{PageUrl}}",
                "assets": [
                  { "name": "TimeGuard-Setup-3.3.0-rc.1-win-x64.exe", "browser_download_url": "https://github.com/TimeGuardOSS/TimeGuard/releases/download/v3.3.0-rc.1/TimeGuard-Setup-3.3.0-rc.1-win-x64.exe", "size": 100 }
                ]
              }
            ]
            """;
        var (client, handler, http) = CreateClient((_, _) => Task.FromResult(JsonResponse(json)));
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None);

        Assert.Null(lookup.Selected);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task GetLatest_without_checksum_asset_returns_selected_with_null_sha()
    {
        var (client, handler, http) = CreateClient((_, _) =>
            Task.FromResult(JsonResponse(ReleaseJson(checksumUrl: null))));
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None);

        Assert.NotNull(lookup.Selected);
        Assert.Equal("3.1.0", lookup.Selected!.Version.ToString());
        Assert.Null(lookup.Selected.ChecksumFile);
        Assert.Null(lookup.InstallerSha256);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task GetLatest_legacy_v3_0_0_without_checksum_is_offered_for_manual_install_only()
    {
        var pageUrl = "https://github.com/TimeGuardOSS/TimeGuard/releases/tag/v3.0.0";
        var (client, handler, http) = CreateClient((_, _) => Task.FromResult(JsonResponse(ReleaseJson(
            tag: "v3.0.0",
            checksumUrl: null,
            pageUrl: pageUrl,
            installerName: "TimeGuard-Setup-3.0.0-win-x64.exe"))));
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("2.9.0"), CancellationToken.None);

        Assert.NotNull(lookup.Selected);
        Assert.Equal("3.0.0", lookup.Selected!.Version.ToString());
        Assert.NotNull(lookup.Selected.Installer);
        Assert.Null(lookup.Selected.ChecksumFile);
        Assert.Null(lookup.InstallerSha256);
        Assert.Equal(pageUrl, lookup.Selected.Release.PageUrl);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task GetLatest_release_without_installer_returns_selected_without_installer_or_checksum_fetch()
    {
        var pageUrl = "https://github.com/TimeGuardOSS/TimeGuard/releases/tag/v3.1.0";
        var releaseJson = $$"""
            [
              {
                "tag_name": "v3.1.0",
                "draft": false,
                "prerelease": false,
                "html_url": "{{pageUrl}}",
                "assets": [
                  {
                    "name": "notes.txt",
                    "browser_download_url": "{{PageUrl}}",
                    "size": 10
                  },
                  {
                    "name": "SHA256SUMS",
                    "browser_download_url": "{{ChecksumUrl}}",
                    "size": 128
                  }
                ]
              }
            ]
            """;
        var (client, handler, http) = CreateClient((_, _) => Task.FromResult(JsonResponse(releaseJson)));
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None);

        Assert.NotNull(lookup.Selected);
        Assert.Equal("3.1.0", lookup.Selected!.Version.ToString());
        Assert.Null(lookup.Selected.Installer);
        Assert.Null(lookup.Selected.ChecksumFile);
        Assert.Null(lookup.InstallerSha256);
        Assert.Equal(pageUrl, lookup.Selected.Release.PageUrl);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task GetLatest_malformed_checksum_manifest_returns_selected_with_null_sha_and_warns()
    {
        var logger = new RecordingLogger<GitHubUpdateClient>();
        var (client, _, http) = CreateClient(
            (request, _) => Task.FromResult(
                request.RequestUri!.AbsoluteUri == ReleasesUrl
                    ? JsonResponse(ReleaseJson())
                    : TextResponse("not a checksum manifest")),
            logger: logger);
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None);

        Assert.NotNull(lookup.Selected);
        Assert.Null(lookup.InstallerSha256);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task GetLatest_checksum_manifest_missing_installer_entry_returns_selected_with_null_sha_and_warns()
    {
        var logger = new RecordingLogger<GitHubUpdateClient>();
        var (client, _, http) = CreateClient(
            (request, _) => Task.FromResult(
                request.RequestUri!.AbsoluteUri == ReleasesUrl
                    ? JsonResponse(ReleaseJson())
                    : TextResponse($"{ShaLower}  other-file.exe\n")),
            logger: logger);
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None);

        Assert.NotNull(lookup.Selected);
        Assert.Null(lookup.InstallerSha256);
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("TimeGuard-Setup-3.1.0-win-x64.exe", warning.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetLatest_http_error_becomes_update_check_exception(HttpStatusCode statusCode)
    {
        var (client, _, http) = CreateClient((_, _) => Task.FromResult(JsonResponse("{}", statusCode)));
        using var httpScope = http;

        var exception = await Assert.ThrowsAsync<UpdateCheckException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None));

        Assert.Contains(((int)statusCode).ToString(), exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ broken")]
    [InlineData("{}")]
    [InlineData("[{\"draft\": false}]")]
    [InlineData("[{\"tag_name\": \"v3.1.0\", \"assets\": \"bad\"}]")]
    public async Task GetLatest_invalid_or_empty_json_becomes_update_check_exception(string body)
    {
        var (client, _, http) = CreateClient((_, _) => Task.FromResult(TextResponse(body)));
        using var httpScope = http;

        await Assert.ThrowsAsync<UpdateCheckException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None));
    }

    [Fact]
    public async Task GetLatest_oversized_content_length_is_rejected()
    {
        var options = new UpdateOptions { MaxResponseBytes = 128 };
        var (client, _, http) = CreateClient(
            (_, _) => Task.FromResult(TextResponse(new string('a', 256))),
            options);
        using var httpScope = http;

        var exception = await Assert.ThrowsAsync<UpdateCheckException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None));

        Assert.Contains("too large", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetLatest_oversized_stream_without_content_length_is_rejected()
    {
        var options = new UpdateOptions { MaxResponseBytes = 128 };
        var (client, _, http) = CreateClient(
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new UnknownLengthLargeContent(256),
            }),
            options);
        using var httpScope = http;

        var exception = await Assert.ThrowsAsync<UpdateCheckException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None));

        Assert.Contains("too large", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetLatest_rejects_wrong_host_installer_url_without_sending_further_request()
    {
        var wrongUrl =
            "https://evil.example/TimeGuardOSS/TimeGuard/releases/download/v3.1.0/TimeGuard-Setup-3.1.0-win-x64.exe";
        var (client, handler, http) = CreateClient((_, _) =>
            Task.FromResult(JsonResponse(ReleaseJson(installerUrl: wrongUrl))));
        using var httpScope = http;

        await Assert.ThrowsAnyAsync<UpdateCheckException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None));

        Assert.Single(handler.Requests);
        Assert.Equal(ReleasesUrl, handler.Requests[0].Uri.AbsoluteUri);
    }

    [Fact]
    public async Task GetLatest_rejects_wrong_host_checksum_url_without_fetching_checksum()
    {
        var wrongChecksumUrl =
            "https://evil.example/TimeGuardOSS/TimeGuard/releases/download/v3.1.0/SHA256SUMS";
        var (client, handler, http) = CreateClient((_, _) =>
            Task.FromResult(JsonResponse(ReleaseJson(checksumUrl: wrongChecksumUrl))));
        using var httpScope = http;

        await Assert.ThrowsAnyAsync<UpdateCheckException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None));

        Assert.Single(handler.Requests);
        Assert.Equal(ReleasesUrl, handler.Requests[0].Uri.AbsoluteUri);
    }

    [Fact]
    public async Task GetLatest_follows_allowed_redirect_for_checksum()
    {
        const string redirectUrl =
            "https://release-assets.githubusercontent.com/assets/SHA256SUMS";
        var (client, handler, http) = CreateClient((request, _) =>
        {
            if (request.RequestUri!.AbsoluteUri == ReleasesUrl)
            {
                return Task.FromResult(JsonResponse(ReleaseJson()));
            }

            if (request.RequestUri.AbsoluteUri == ChecksumUrl)
            {
                return Task.FromResult(RedirectResponse(redirectUrl));
            }

            return Task.FromResult(TextResponse($"{ShaLower}  TimeGuard-Setup-3.1.0-win-x64.exe\n"));
        });
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None);

        Assert.Equal(ShaLower, lookup.InstallerSha256);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(redirectUrl, handler.Requests[2].Uri.AbsoluteUri);
        Assert.Equal("TimeGuardSvc/3.0.0", handler.Requests[2].UserAgent);
    }

    [Theory]
    [InlineData("https://evil.example/SHA256SUMS")]
    [InlineData("http://release-assets.githubusercontent.com/SHA256SUMS")]
    [InlineData("https://user@objects.githubusercontent.com/SHA256SUMS")]
    public async Task GetLatest_rejects_disallowed_redirect_destination(string location)
    {
        var (client, handler, http) = CreateClient((request, _) =>
        {
            if (request.RequestUri!.AbsoluteUri == ReleasesUrl)
            {
                return Task.FromResult(JsonResponse(ReleaseJson()));
            }

            return Task.FromResult(RedirectResponse(location));
        });
        using var httpScope = http;

        await Assert.ThrowsAnyAsync<UpdateCheckException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None));

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task GetLatest_rejects_more_than_five_redirects()
    {
        var (client, handler, http) = CreateClient((request, _) =>
        {
            if (request.RequestUri!.AbsoluteUri == ReleasesUrl)
            {
                return Task.FromResult(JsonResponse(ReleaseJson()));
            }

            return Task.FromResult(RedirectResponse(
                "https://objects.githubusercontent.com/assets/SHA256SUMS"));
        });
        using var httpScope = http;

        await Assert.ThrowsAnyAsync<UpdateCheckException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None));

        // Initial releases request, initial checksum request and five followed redirects.
        Assert.Equal(7, handler.Requests.Count);
    }

    [Fact]
    public async Task GetLatest_request_timeout_becomes_update_check_exception()
    {
        var options = new UpdateOptions { RequestTimeout = TimeSpan.FromMilliseconds(50) };
        var (client, _, http) = CreateClient(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return JsonResponse("[]");
        }, options);
        using var httpScope = http;

        var exception = await Assert.ThrowsAsync<UpdateCheckException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None));

        Assert.Contains("timed out", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetLatest_caller_cancellation_propagates()
    {
        using var cts = new CancellationTokenSource();
        var (client, _, http) = CreateClient(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return JsonResponse("[]");
        });
        using var httpScope = http;

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), cts.Token));
    }

    [Fact]
    public async Task GetLatest_checksum_http_error_degrades_to_manual_fallback_and_warns()
    {
        var logger = new RecordingLogger<GitHubUpdateClient>();
        var (client, handler, http) = CreateClient(
            (request, _) => Task.FromResult(
                request.RequestUri!.AbsoluteUri == ReleasesUrl
                    ? JsonResponse(ReleaseJson())
                    : JsonResponse("{}", HttpStatusCode.BadGateway)),
            logger: logger);
        using var httpScope = http;

        var lookup = await client.GetLatestAsync(SemanticVersion.Parse("3.0.0"), CancellationToken.None);

        Assert.NotNull(lookup.Selected);
        Assert.Null(lookup.InstallerSha256);
        Assert.NotNull(lookup.Selected!.Installer);
        Assert.Equal(PageUrl, lookup.Selected.Release.PageUrl);
        Assert.Equal(2, handler.Requests.Count);
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("SHA256SUMS", warning.Message, StringComparison.Ordinal);
    }
}
