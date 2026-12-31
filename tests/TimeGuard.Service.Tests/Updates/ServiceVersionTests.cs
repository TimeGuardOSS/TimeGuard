using TimeGuard.Core;
using TimeGuard.Service.Updates;

namespace TimeGuard.Service.Tests.Updates;

public sealed class ServiceVersionTests
{
    [Fact]
    public void Resolve_strips_build_metadata_from_informational_version()
    {
        var version = ServiceVersion.Resolve("3.1.2+build.7", new Version(1, 0, 0, 0));

        Assert.Equal("3.1.2", version.ToString());
        Assert.Null(version.BuildMetadata);
    }

    [Fact]
    public void Resolve_keeps_prerelease_when_stripping_build_metadata()
    {
        var version = ServiceVersion.Resolve("3.2.0-rc.1+metadata", new Version(1, 0, 0, 0));

        Assert.Equal("3.2.0-rc.1", version.ToString());
    }

    [Fact]
    public void Resolve_falls_back_to_assembly_version()
    {
        var version = ServiceVersion.Resolve("not-a-version", new Version(4, 2, 1, 9));

        Assert.Equal("4.2.1", version.ToString());
    }

    [Fact]
    public void Resolve_falls_back_to_zero_when_no_valid_version_is_available()
    {
        var missingBuild = ServiceVersion.Resolve(null, new Version(1, 2));
        var noVersion = ServiceVersion.Resolve(" ", null);

        Assert.Equal("0.0.0", missingBuild.ToString());
        Assert.Equal("0.0.0", noVersion.ToString());
    }

    [Fact]
    public void Current_is_a_parseable_semantic_version_without_build_metadata()
    {
        Assert.True(SemanticVersion.TryParse(ServiceVersion.Current.ToString(), out var parsed));
        Assert.Equal(ServiceVersion.Current, parsed);
        Assert.Null(ServiceVersion.Current.BuildMetadata);
    }
}
