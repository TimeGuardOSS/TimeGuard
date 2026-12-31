namespace TimeGuard.Core.Tests;

public sealed class UpdateReleaseSelectorTests
{
    private static UpdateReleaseAsset Asset(
        string name,
        long sizeBytes = 1000,
        string? url = null) =>
        new()
        {
            Name = name,
            DownloadUrl = url ?? $"https://github.com/example/releases/download/{name}",
            SizeBytes = sizeBytes,
        };

    private static UpdateRelease Release(
        string tag,
        bool draft = false,
        bool prerelease = false,
        IEnumerable<UpdateReleaseAsset>? assets = null,
        string? pageUrl = null) =>
        new()
        {
            Tag = tag,
            IsDraft = draft,
            IsPrerelease = prerelease,
            PublishedAtUtc = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            PageUrl = pageUrl ?? $"https://github.com/example/releases/tag/{tag}",
            Assets = assets is null ? [] : [.. assets],
        };

    private static List<UpdateReleaseAsset> AssetsFor(string version, bool withChecksum = true)
    {
        var assets = new List<UpdateReleaseAsset>
        {
            Asset($"TimeGuard-Setup-{version}-win-x64.exe", 1024),
        };
        if (withChecksum)
        {
            assets.Add(Asset("SHA256SUMS", 128));
        }

        return assets;
    }

    [Fact]
    public void Selects_highest_newer_stable_release_with_installer()
    {
        var current = SemanticVersion.Parse("3.0.0");
        var releases = new[]
        {
            Release("v3.1.0", assets: AssetsFor("3.1.0"), pageUrl: "https://example.test/v3.1.0"),
            Release("v3.2.0", assets: AssetsFor("3.2.0"), pageUrl: "https://example.test/v3.2.0"),
            Release("v3.1.5", assets: AssetsFor("3.1.5")),
        };

        var selected = UpdateReleaseSelector.SelectLatest(releases, current);

        Assert.NotNull(selected);
        Assert.Equal("v3.2.0", selected.Release.Tag);
        Assert.Equal("3.2.0", selected.Version.ToString());
        Assert.Equal("TimeGuard-Setup-3.2.0-win-x64.exe", selected.Installer!.Name);
        Assert.Equal("SHA256SUMS", selected.ChecksumFile?.Name);
        Assert.Equal("https://example.test/v3.2.0", selected.Release.PageUrl);
    }

    [Fact]
    public void Skips_drafts_prereleases_invalid_tags_and_current_or_older_versions()
    {
        var current = SemanticVersion.Parse("3.2.0");
        var releases = new[]
        {
            Release("v4.0.0", draft: true, assets: AssetsFor("4.0.0")),
            Release("v3.9.0", prerelease: true, assets: AssetsFor("3.9.0")),
            Release("v3.8.0-rc.1", assets: AssetsFor("3.8.0-rc.1")),
            Release("not-a-version", assets: AssetsFor("not-a-version")),
            Release("v3.2.0", assets: AssetsFor("3.2.0")),
            Release("v3.1.0", assets: AssetsFor("3.1.0")),
            Release("v3.3.5", assets: AssetsFor("3.3.5")),
        };

        var selected = UpdateReleaseSelector.SelectLatest(releases, current);

        Assert.NotNull(selected);
        Assert.Equal("v3.3.5", selected.Release.Tag);
    }

    [Fact]
    public void Selects_latest_release_without_usable_installer_for_manual_fallback()
    {
        var current = SemanticVersion.Parse("3.0.0");
        var releases = new[]
        {
            Release("v3.1.0", assets: AssetsFor("3.1.0")),
            Release("v3.2.0", assets: [Asset("SHA256SUMS")]),
            Release(
                "v3.3.0",
                assets: [Asset("TimeGuard-Setup-3.3.0-win-x64.exe", url: " ")]),
        };

        var selected = UpdateReleaseSelector.SelectLatest(releases, current);

        Assert.NotNull(selected);
        Assert.Equal("v3.3.0", selected.Release.Tag);
        Assert.Null(selected.Installer);
        Assert.Null(selected.ChecksumFile);
        Assert.Equal("https://github.com/example/releases/tag/v3.3.0", selected.Release.PageUrl);
    }

    [Fact]
    public void Skips_release_with_build_metadata_tag()
    {
        var current = SemanticVersion.Parse("3.0.0");
        var releases = new[]
        {
            Release("v3.2.0+build.1", assets: AssetsFor("3.2.0+build.1")),
            Release("v3.1.0", assets: AssetsFor("3.1.0")),
        };

        var selected = UpdateReleaseSelector.SelectLatest(releases, current);

        Assert.NotNull(selected);
        Assert.Equal("v3.1.0", selected.Release.Tag);
    }

    [Theory]
    [InlineData("http://example.test/TimeGuard-Setup-3.1.0-win-x64.exe")]
    [InlineData("file:///C:/TimeGuard-Setup-3.1.0-win-x64.exe")]
    [InlineData("/releases/TimeGuard-Setup-3.1.0-win-x64.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData(" ")]
    public void Ignores_non_https_installer_url_and_offers_manual_fallback(string url)
    {
        var current = SemanticVersion.Parse("3.0.0");
        var release = Release(
            "v3.1.0",
            assets:
            [
                Asset("TimeGuard-Setup-3.1.0-win-x64.exe", url: url),
                Asset("SHA256SUMS"),
            ]);

        var selected = UpdateReleaseSelector.SelectLatest([release], current);

        Assert.NotNull(selected);
        Assert.Null(selected.Installer);
        Assert.Null(selected.ChecksumFile);
    }

    [Fact]
    public void Release_without_installer_does_not_select_checksum_asset()
    {
        var current = SemanticVersion.Parse("3.0.0");
        var release = Release("v3.1.0", assets: [Asset("SHA256SUMS")]);

        var selected = UpdateReleaseSelector.SelectLatest([release], current);

        Assert.NotNull(selected);
        Assert.Null(selected.Installer);
        Assert.Null(selected.ChecksumFile);
    }

    [Fact]
    public void Ignores_non_https_checksum_url_but_still_selects_installer()
    {
        var current = SemanticVersion.Parse("3.0.0");
        var release = Release(
            "v3.1.0",
            assets:
            [
                Asset("TimeGuard-Setup-3.1.0-win-x64.exe"),
                Asset("SHA256SUMS", url: "http://example.test/SHA256SUMS"),
            ]);

        var selected = UpdateReleaseSelector.SelectLatest([release], current);

        Assert.NotNull(selected);
        Assert.Null(selected.ChecksumFile);
    }

    [Fact]
    public void Returns_null_when_no_newer_stable_release_exists()
    {
        var current = SemanticVersion.Parse("3.0.0");
        var releases = new[]
        {
            Release("v3.0.0", assets: AssetsFor("3.0.0")),
            Release("v2.9.0", assets: AssetsFor("2.9.0")),
            Release("v3.1.0", prerelease: true, assets: AssetsFor("3.1.0")),
        };

        Assert.Null(UpdateReleaseSelector.SelectLatest(releases, current));
        Assert.Null(UpdateReleaseSelector.SelectLatest([], current));
    }

    [Fact]
    public void Checksum_asset_is_optional_and_lookup_is_case_insensitive()
    {
        var current = SemanticVersion.Parse("3.0.0");
        var withoutChecksum = Release("v3.1.0", assets: AssetsFor("3.1.0", withChecksum: false));
        var selectedWithoutChecksum = UpdateReleaseSelector.SelectLatest([withoutChecksum], current);

        Assert.NotNull(selectedWithoutChecksum);
        Assert.Null(selectedWithoutChecksum.ChecksumFile);

        var withLowerCaseNames = Release(
            "v3.1.0",
            assets:
            [
                Asset("timeguard-setup-3.1.0-win-x64.EXE"),
                Asset("sha256sums"),
            ]);
        var selected = UpdateReleaseSelector.SelectLatest([withLowerCaseNames], current);

        Assert.NotNull(selected);
        Assert.Equal("timeguard-setup-3.1.0-win-x64.EXE", selected.Installer!.Name);
        Assert.Equal("sha256sums", selected.ChecksumFile?.Name);
    }

    [Fact]
    public void Installer_file_name_uses_semver_core_and_suffix()
    {
        Assert.Equal(
            "TimeGuard-Setup-4.5.6-win-x64.exe",
            UpdateReleaseSelector.GetInstallerFileName(SemanticVersion.Parse("v4.5.6")));
        Assert.Throws<ArgumentNullException>(
            () => UpdateReleaseSelector.GetInstallerFileName(null!));
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        var current = SemanticVersion.Parse("3.0.0");

        Assert.Throws<ArgumentNullException>(
            () => UpdateReleaseSelector.SelectLatest(null!, current));
        Assert.Throws<ArgumentNullException>(
            () => UpdateReleaseSelector.SelectLatest([], null!));
    }
}
