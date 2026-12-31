using System.IO.Compression;
using System.Text;
using TimeGuard.Setup.Core.Installation;

namespace TimeGuard.Setup.Tests;

public sealed class PayloadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"tg-setup-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Manifest_Serialize_RoundTrips_AndValidates()
    {
        var manifest = new PayloadManifest
        {
            Version = "1.2.3",
            Files =
            [
                new PayloadFileEntry
                {
                    Path = "TimeGuardSvc.exe",
                    Size = 10,
                    Sha256 = new string('a', 64),
                },
            ],
        };

        var json = PayloadManifestJson.Serialize(manifest);
        var parsed = PayloadManifestJson.Deserialize(json);

        Assert.Equal("1.2.3", parsed.Version);
        Assert.Equal(10, parsed.TotalBytes);
        Assert.Equal("TimeGuardSvc.exe", Assert.Single(parsed.Files).Path);
    }

    [Theory]
    [InlineData("../evil.exe")]
    [InlineData("a/../../evil.exe")]
    [InlineData("/abs.exe")]
    [InlineData("\\abs.exe")]
    [InlineData("C:/evil.exe")]
    [InlineData("a//b")]
    [InlineData("")]
    [InlineData(".")]
    public void Manifest_Rejects_UnsafePaths(string path)
    {
        Assert.False(PayloadManifest.IsSafeRelativePath(path));
    }

    [Fact]
    public void Manifest_Rejects_DuplicatePath_AndBadHash()
    {
        var entry = new PayloadFileEntry { Path = "a.exe", Size = 1, Sha256 = new string('0', 64) };
        var duplicate = new PayloadManifest { Version = "1.0.0", Files = [entry, entry] };
        Assert.Throws<InvalidDataException>(() => duplicate.Validate());

        var badHash = new PayloadManifest
        {
            Version = "1.0.0",
            Files = [entry with { Sha256 = "not-a-hash" }],
        };
        Assert.Throws<InvalidDataException>(() => badHash.Validate());
    }

    [Fact]
    public async Task Extractor_ExtractsValidPayload_AndReportsProgress()
    {
        var files = TestPayload.ValidAppFiles();
        var bytes = TestPayload.BuildZip("1.0.0", files);
        var workspace = Path.Combine(_root, "workspace");
        var progress = new List<PayloadProgress>();
        var extractor = new ZipPayloadExtractor();

        var extracted = await extractor.ExtractAsync(
            new MemoryStream(bytes),
            workspace,
            new InlineProgress<PayloadProgress>(progress.Add));

        Assert.Equal("1.0.0", extracted.Manifest.Version);
        Assert.Equal(Path.Combine(workspace, "app"), extracted.AppDirectory);
        foreach (var (path, content) in files)
        {
            var extractedPath = Path.Combine(extracted.AppDirectory, path.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(extractedPath), path);
            Assert.Equal(content, await File.ReadAllTextAsync(extractedPath));
        }

        Assert.NotEmpty(progress);
        Assert.Equal(1, progress[^1].Fraction, 3);
        Assert.True(progress.Zip(progress.Skip(1), (a, b) => b.ProcessedBytes >= a.ProcessedBytes).All(x => x));
    }

    [Fact]
    public async Task Extractor_Rejects_HashMismatch()
    {
        var files = TestPayload.ValidAppFiles();
        var bytes = BuildWithTamperedHash(files);
        var extractor = new ZipPayloadExtractor();

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() =>
            extractor.ExtractAsync(new MemoryStream(bytes), Path.Combine(_root, "w")));
        Assert.Contains("Контрольная сумма", ex.Message);
    }

    [Fact]
    public async Task Extractor_Rejects_MissingManifest()
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("app/TimeGuardSvc.exe");
            await using var stream = entry.Open();
            await stream.WriteAsync(Encoding.UTF8.GetBytes("x"));
        }

        memory.Position = 0;
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ZipPayloadExtractor().ExtractAsync(memory, Path.Combine(_root, "w")));
        Assert.Contains("manifest.json", ex.Message);
    }

    [Fact]
    public async Task Extractor_Rejects_ExtraFile_AndTraversal()
    {
        var files = TestPayload.ValidAppFiles();
        var manifest = BuildManifest("1.0.0", files);
        var extraZip = TestPayload.BuildCustomZip(
            manifest,
            files.Select(pair => ($"app/{pair.Key}", pair.Value))
                .Append(("app/extra.bin", "extra")));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ZipPayloadExtractor().ExtractAsync(new MemoryStream(extraZip), Path.Combine(_root, "w1")));

        var traversalZip = TestPayload.BuildCustomZip(
            manifest,
            files.Select(pair => ($"app/{pair.Key}", pair.Value))
                .Append(("app/../evil.txt", "evil")));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ZipPayloadExtractor().ExtractAsync(new MemoryStream(traversalZip), Path.Combine(_root, "w2")));
        Assert.False(File.Exists(Path.Combine(_root, "w2", "evil.txt")));
    }

    [Fact]
    public async Task Extractor_Rejects_MissingFileFromManifest()
    {
        var files = TestPayload.ValidAppFiles();
        var manifest = BuildManifest("1.0.0", files);
        var zip = TestPayload.BuildCustomZip(
            manifest,
            files.Where(pair => pair.Key != SetupConstants.CliExeFileName)
                .Select(pair => ($"app/{pair.Key}", pair.Value)));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ZipPayloadExtractor().ExtractAsync(new MemoryStream(zip), Path.Combine(_root, "w")));
    }

    private static string BuildManifest(string version, IReadOnlyDictionary<string, string> files)
    {
        var manifest = new PayloadManifest
        {
            Version = version,
            Files = files.Select(pair => new PayloadFileEntry
            {
                Path = pair.Key,
                Size = Encoding.UTF8.GetByteCount(pair.Value),
                Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(pair.Value))).ToLowerInvariant(),
            }).ToList(),
        };
        return PayloadManifestJson.Serialize(manifest);
    }

    private static byte[] BuildWithTamperedHash(IReadOnlyDictionary<string, string> files)
    {
        var manifest = new PayloadManifest
        {
            Version = "1.0.0",
            Files = files.Select(pair => new PayloadFileEntry
            {
                Path = pair.Key,
                Size = Encoding.UTF8.GetByteCount(pair.Value),
                Sha256 = new string('0', 64),
            }).ToList(),
        };
        return TestPayload.BuildCustomZip(
            PayloadManifestJson.Serialize(manifest),
            files.Select(pair => ($"app/{pair.Key}", pair.Value)));
    }
}
