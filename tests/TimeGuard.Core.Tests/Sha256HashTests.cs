using System.Text;

namespace TimeGuard.Core.Tests;


public class Sha256HashTests
{
    private const string AbcHash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    [Fact]
    public void Normalize_lowercases_and_trims()
    {
        Assert.Equal(AbcHash, Sha256Hash.Normalize("  " + AbcHash.ToUpperInvariant() + "  "));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void Invalid_hash_is_rejected(string hash)
    {
        Assert.False(Sha256Hash.TryNormalize(hash, out _));
        Assert.Throws<FormatException>(() => Sha256Hash.Normalize(hash));
    }

    [Fact]
    public void Computes_known_sha256_vector()
    {
        Assert.Equal(AbcHash, Sha256Hash.Compute(Encoding.ASCII.GetBytes("abc")));
    }

}
