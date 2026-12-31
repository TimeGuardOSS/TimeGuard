namespace TimeGuard.App.Core.Services;

/// <summary>Verifies a downloaded update installer against the expected SHA-256.</summary>
public interface IUpdateFileVerifier
{
    Task<bool> VerifyAsync(
        string filePath,
        string expectedSha256,
        CancellationToken cancellationToken = default);
}
