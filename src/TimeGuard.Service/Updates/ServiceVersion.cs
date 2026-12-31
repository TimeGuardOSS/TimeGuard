using System.Reflection;
using TimeGuard.Core;

namespace TimeGuard.Service.Updates;

/// <summary>
/// Installed service version derived from the assembly informational version with
/// build metadata stripped, falling back to the assembly version or 0.0.0.
/// </summary>
public static class ServiceVersion
{
    private static readonly SemanticVersion Fallback = SemanticVersion.Parse("0.0.0");

    public static SemanticVersion Current { get; } = ResolveCurrent();

    internal static SemanticVersion Resolve(string? informationalVersion, Version? assemblyVersion)
    {
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            var text = informationalVersion.Trim();
            var metadataIndex = text.IndexOf('+');
            if (metadataIndex >= 0)
            {
                text = text[..metadataIndex];
            }

            if (SemanticVersion.TryParse(text, out var parsed))
            {
                return parsed;
            }
        }

        if (assemblyVersion is not null
            && assemblyVersion.Major >= 0
            && assemblyVersion.Minor >= 0
            && assemblyVersion.Build >= 0)
        {
            var text = $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}";
            if (SemanticVersion.TryParse(text, out var parsed))
            {
                return parsed;
            }
        }

        return Fallback;
    }

    private static SemanticVersion ResolveCurrent()
    {
        var assembly = typeof(ServiceVersion).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        return Resolve(informational, assembly.GetName().Version);
    }
}
