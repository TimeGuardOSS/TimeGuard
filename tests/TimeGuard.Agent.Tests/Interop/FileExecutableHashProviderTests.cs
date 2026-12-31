using System.Security.Cryptography;
using TimeGuard.Agent.Interop;
using TimeGuard.Core;

namespace TimeGuard.Agent.Tests.Interop;

public sealed class FileExecutableHashProviderTests
{
    [Fact]
    public void Computes_lowercase_sha256_for_existing_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "TimeGuard.Agent.Tests." + Guid.NewGuid().ToString("N") + ".exe");
        var bytes = "TimeGuard test executable"u8.ToArray();
        try
        {
            File.WriteAllBytes(path, bytes);
            var expected = Convert.ToHexStringLower(SHA256.HashData(bytes));

            var actual = new FileExecutableHashProvider().TryComputeSha256(path);

            Assert.Equal(expected, actual);
            Assert.Equal(64, actual?.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Caches_hash_until_file_changes()
    {
        var path = Path.Combine(Path.GetTempPath(), "TimeGuard.Agent.Tests." + Guid.NewGuid().ToString("N") + ".exe");
        var firstBytes = "TimeGuard first executable"u8.ToArray();
        var changedBytes = "TimeGuard executable with changed content"u8.ToArray();
        try
        {
            File.WriteAllBytes(path, firstBytes);
            var calls = 0;
            var provider = new FileExecutableHashProvider(filePath =>
            {
                calls++;
                return ExecutableFileHash.Compute(filePath);
            });

            var first = provider.TryComputeSha256(path);
            var second = provider.TryComputeSha256(path);

            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(firstBytes)), first);
            Assert.Equal(first, second);
            Assert.Equal(1, calls);

            File.WriteAllBytes(path, changedBytes);
            var changed = provider.TryComputeSha256(path);

            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(changedBytes)), changed);
            Assert.Equal(2, calls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Returns_null_for_blank_missing_or_directory_path()
    {
        var provider = new FileExecutableHashProvider();
        var missing = Path.Combine(Path.GetTempPath(), "TimeGuard.Agent.Tests." + Guid.NewGuid().ToString("N") + ".exe");

        Assert.Null(provider.TryComputeSha256(" "));
        Assert.Null(provider.TryComputeSha256(missing));
        Assert.Null(provider.TryComputeSha256(Path.GetTempPath()));
    }
}
