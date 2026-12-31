using System.Reflection;

namespace TimeGuard.Setup.Core.Installation;

/// <summary>Определяет отображаемую версию установщика/деинсталлятора из метаданных сборки.</summary>
public static class SetupVersion
{
    public const string Fallback = "1.0.0";

    public static string GetDisplayVersion(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plusIndex = informational.IndexOf('+');
            var version = plusIndex > 0 ? informational[..plusIndex] : informational;
            if (!string.IsNullOrWhiteSpace(version))
            {
                return version;
            }
        }

        var assemblyVersion = assembly.GetName().Version;
        return assemblyVersion is null ? Fallback : assemblyVersion.ToString(3);
    }
}
