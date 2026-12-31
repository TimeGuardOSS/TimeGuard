namespace TimeGuard.Core.Tests;

public sealed class Sha256ChecksumManifestTests
{
    private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string HashB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void Parses_standard_entries_normalizes_hashes_and_ignores_bom_and_blank_lines()
    {
        var content =
            "\uFEFF" + HashA.ToUpperInvariant() + "  TimeGuard-Setup-3.1.0-win-x64.exe\r\n" +
            "\r\n" +
            HashB + "\t*SHA256SUMS\n";

        var manifest = Sha256ChecksumManifest.Parse(content);

        Assert.Equal(2, manifest.Checksums.Count);
        Assert.True(manifest.TryGetHash("TimeGuard-Setup-3.1.0-win-x64.exe", out var installerHash));
        Assert.Equal(HashA, installerHash);
        Assert.True(manifest.TryGetHash("sha256sums", out var checksumHash));
        Assert.Equal(HashB, checksumHash);
    }

    [Fact]
    public void Empty_or_blank_manifest_has_no_entries()
    {
        var empty = Sha256ChecksumManifest.Parse(string.Empty);
        var blank = Sha256ChecksumManifest.Parse(" \r\n\t\n");

        Assert.Empty(empty.Checksums);
        Assert.Empty(blank.Checksums);
        Assert.False(blank.TryGetHash("SHA256SUMS", out _));
        Assert.False(blank.TryGetHash(null, out _));
        Assert.False(blank.TryGetHash(" ", out _));
    }

    [Theory]
    [InlineData("not-a-hash  file.exe")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  file.exe")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz  file.exe")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa ")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa *")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  a.exe\naaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  A.EXE")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa  a.exe\nbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb  a.exe")]
    public void Malformed_or_duplicate_manifest_is_rejected(string content)
    {
        Assert.Throws<FormatException>(() => Sha256ChecksumManifest.Parse(content));
    }

    [Fact]
    public void Null_manifest_content_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => Sha256ChecksumManifest.Parse(null!));
    }
}
