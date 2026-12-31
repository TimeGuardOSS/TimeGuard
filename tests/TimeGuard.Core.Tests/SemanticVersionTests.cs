namespace TimeGuard.Core.Tests;

public sealed class SemanticVersionTests
{
    [Theory]
    [InlineData("1.2.3", 1, 2, 3, null, null, "1.2.3")]
    [InlineData("v3.1.0", 3, 1, 0, null, null, "3.1.0")]
    [InlineData("  V2.0.1  ", 2, 0, 1, null, null, "2.0.1")]
    [InlineData("1.0.0-alpha", 1, 0, 0, "alpha", null, "1.0.0-alpha")]
    [InlineData("1.0.0-alpha.1", 1, 0, 0, "alpha.1", null, "1.0.0-alpha.1")]
    [InlineData("1.0.0+build.5", 1, 0, 0, null, "build.5", "1.0.0+build.5")]
    [InlineData("v1.0.0-beta.2+exp.sha", 1, 0, 0, "beta.2", "exp.sha", "1.0.0-beta.2+exp.sha")]
    public void Parse_accepts_valid_versions_and_normalizes_to_string(
        string input,
        int major,
        int minor,
        int patch,
        string? preRelease,
        string? buildMetadata,
        string expectedText)
    {
        var version = SemanticVersion.Parse(input);

        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(patch, version.Patch);
        Assert.Equal(preRelease, version.PreRelease);
        Assert.Equal(buildMetadata, version.BuildMetadata);
        Assert.Equal(expectedText, version.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.03")]
    [InlineData("1.2.-3")]
    [InlineData("1.2.x")]
    [InlineData("v")]
    [InlineData("vv1.2.3")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3+")]
    [InlineData("1.2.3-alpha..1")]
    [InlineData("1.0.0-01")]
    [InlineData("1.0.0-alpha_1")]
    [InlineData("1.0.0+build_1")]
    [InlineData("1.0.0+a+b")]
    [InlineData("2147483648.0.0")]
    public void Invalid_versions_are_rejected(string? input)
    {
        Assert.False(SemanticVersion.TryParse(input, out _));
        Assert.Throws<FormatException>(() => SemanticVersion.Parse(input!));
    }

    [Fact]
    public void Pre_release_versions_follow_semver_precedence()
    {
        var ordered = new[]
        {
            "1.0.0-alpha",
            "1.0.0-alpha.1",
            "1.0.0-alpha.beta",
            "1.0.0-beta",
            "1.0.0-beta.2",
            "1.0.0-beta.11",
            "1.0.0-rc.1",
            "1.0.0",
        }.Select(SemanticVersion.Parse).ToArray();

        for (var index = 0; index < ordered.Length - 1; index++)
        {
            Assert.True(ordered[index] < ordered[index + 1]);
            Assert.True(ordered[index + 1] > ordered[index]);
            Assert.True(ordered[index] <= ordered[index + 1]);
            Assert.True(ordered[index + 1] >= ordered[index]);
        }
    }

    [Fact]
    public void Numeric_pre_release_identifiers_are_compared_numerically()
    {
        Assert.True(SemanticVersion.Parse("1.0.0-beta.2") < SemanticVersion.Parse("1.0.0-beta.11"));
        Assert.True(SemanticVersion.Parse("1.0.0-2") < SemanticVersion.Parse("1.0.0-10"));
        Assert.True(SemanticVersion.Parse("1.0.0-10") < SemanticVersion.Parse("1.0.0-alpha"));
    }

    [Fact]
    public void Core_components_are_compared_in_order()
    {
        Assert.True(SemanticVersion.Parse("1.9.9") < SemanticVersion.Parse("2.0.0"));
        Assert.True(SemanticVersion.Parse("2.0.0") < SemanticVersion.Parse("2.0.1"));
        Assert.True(SemanticVersion.Parse("2.0.10") < SemanticVersion.Parse("2.1.0"));
    }

    [Fact]
    public void Build_metadata_does_not_change_precedence()
    {
        var first = SemanticVersion.Parse("1.0.0+1");
        var second = SemanticVersion.Parse("1.0.0+2");

        Assert.Equal(0, first.CompareTo(second));
        Assert.Equal(0, second.CompareTo(first));
        Assert.NotEqual(first, second);
        Assert.Equal(first, SemanticVersion.Parse("1.0.0+1"));
    }

    [Fact]
    public void Is_stable_is_false_only_for_pre_release_versions()
    {
        Assert.True(SemanticVersion.Parse("1.0.0").IsStable);
        Assert.True(SemanticVersion.Parse("1.0.0+build.1").IsStable);
        Assert.False(SemanticVersion.Parse("1.0.0-rc.1").IsStable);
    }

    [Fact]
    public void Equality_and_operators_handle_null()
    {
        var version = SemanticVersion.Parse("1.2.3");

        Assert.Equal(version, SemanticVersion.Parse("v1.2.3"));
        var equalCopy = SemanticVersion.Parse("1.2.3");
        Assert.True(version == equalCopy);
        Assert.False(version != equalCopy);
        Assert.True(version != null);
        Assert.True((SemanticVersion?)null == null);
        Assert.False(version == null);
    }
}
