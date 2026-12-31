using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using TimeGuard.App.Core.Services;
using TimeGuard.Core;

namespace TimeGuard.App.Services;

/// <summary>Streams a downloaded installer through SHA-256 and compares the expected hash.</summary>
public sealed class WindowsUpdateFileVerifier : IUpdateFileVerifier
{
    private const int BufferSize = 80 * 1024;

    public async Task<bool> VerifyAsync(
        string filePath,
        string expectedSha256,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath)
            || !Sha256Hash.TryNormalize(expectedSha256, out var expected))
        {
            return false;
        }

        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferSize];
        while (true)
        {
            var read = await stream
                .ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            hash.AppendData(buffer, 0, read);
        }

        var actual = Convert.ToHexStringLower(hash.GetHashAndReset());
        return string.Equals(actual, expected, StringComparison.Ordinal);
    }
}
