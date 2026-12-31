using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace TimeGuard.Core;

/// <summary>
/// Semantic Versioning 2.0.0 value with precedence comparison.
/// Parsing accepts an optional leading "v" so release tags and assembly versions can be compared.
/// </summary>
public sealed class SemanticVersion : IComparable<SemanticVersion>, IEquatable<SemanticVersion>
{
    private SemanticVersion(
        int major,
        int minor,
        int patch,
        string? preRelease,
        string? buildMetadata)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = preRelease;
        BuildMetadata = buildMetadata;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    public string? PreRelease { get; }

    public string? BuildMetadata { get; }

    public bool IsStable => PreRelease is null;

    public static SemanticVersion Parse(string value)
    {
        if (!TryParse(value, out var version))
        {
            throw new FormatException($"Invalid semantic version: \"{value}\".");
        }

        return version;
    }

    public static bool TryParse(
        string? value,
        [NotNullWhen(true)] out SemanticVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (text.Length > 1 && (text[0] == 'v' || text[0] == 'V'))
        {
            text = text[1..];
        }

        string? buildMetadata = null;
        var buildSeparator = text.IndexOf('+');
        if (buildSeparator >= 0)
        {
            buildMetadata = text[(buildSeparator + 1)..];
            text = text[..buildSeparator];
            if (!AreValidIdentifiers(buildMetadata, rejectNumericLeadingZeros: false))
            {
                return false;
            }
        }

        string? preRelease = null;
        var preReleaseSeparator = text.IndexOf('-');
        if (preReleaseSeparator >= 0)
        {
            preRelease = text[(preReleaseSeparator + 1)..];
            text = text[..preReleaseSeparator];
            if (!AreValidIdentifiers(preRelease, rejectNumericLeadingZeros: true))
            {
                return false;
            }
        }

        var coreParts = text.Split('.');
        if (coreParts.Length != 3
            || !TryParseCoreNumber(coreParts[0], out var major)
            || !TryParseCoreNumber(coreParts[1], out var minor)
            || !TryParseCoreNumber(coreParts[2], out var patch))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, preRelease, buildMetadata);
        return true;
    }

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var core = Major.CompareTo(other.Major);
        if (core != 0)
        {
            return core;
        }

        core = Minor.CompareTo(other.Minor);
        if (core != 0)
        {
            return core;
        }

        core = Patch.CompareTo(other.Patch);
        if (core != 0)
        {
            return core;
        }

        if (PreRelease is null)
        {
            return other.PreRelease is null ? 0 : 1;
        }

        if (other.PreRelease is null)
        {
            return -1;
        }

        var left = PreRelease.Split('.');
        var right = other.PreRelease.Split('.');
        var count = Math.Min(left.Length, right.Length);
        for (var index = 0; index < count; index++)
        {
            var comparison = ComparePreReleaseIdentifier(left[index], right[index]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    public bool Equals(SemanticVersion? other) =>
        other is not null
        && Major == other.Major
        && Minor == other.Minor
        && Patch == other.Patch
        && string.Equals(PreRelease, other.PreRelease, StringComparison.Ordinal)
        && string.Equals(BuildMetadata, other.BuildMetadata, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as SemanticVersion);

    public override int GetHashCode() =>
        HashCode.Combine(Major, Minor, Patch, PreRelease, BuildMetadata);

    public override string ToString()
    {
        var result = string.Create(
            CultureInfo.InvariantCulture,
            $"{Major}.{Minor}.{Patch}");
        if (PreRelease is not null)
        {
            result += "-" + PreRelease;
        }

        if (BuildMetadata is not null)
        {
            result += "+" + BuildMetadata;
        }

        return result;
    }

    public static bool operator ==(SemanticVersion? left, SemanticVersion? right) =>
        ReferenceEquals(left, right) || left?.Equals(right) == true;

    public static bool operator !=(SemanticVersion? left, SemanticVersion? right) => !(left == right);

    public static bool operator <(SemanticVersion left, SemanticVersion right) =>
        left.CompareTo(right) < 0;

    public static bool operator >(SemanticVersion left, SemanticVersion right) =>
        left.CompareTo(right) > 0;

    public static bool operator <=(SemanticVersion left, SemanticVersion right) =>
        left.CompareTo(right) <= 0;

    public static bool operator >=(SemanticVersion left, SemanticVersion right) =>
        left.CompareTo(right) >= 0;

    private static bool TryParseCoreNumber(string text, out int number)
    {
        number = 0;
        if (text.Length == 0 || (text.Length > 1 && text[0] == '0'))
        {
            return false;
        }

        return text.All(char.IsAsciiDigit)
               && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    private static bool AreValidIdentifiers(string text, bool rejectNumericLeadingZeros)
    {
        if (text.Length == 0)
        {
            return false;
        }

        foreach (var identifier in text.Split('.'))
        {
            if (identifier.Length == 0
                || !identifier.All(IsIdentifierCharacter))
            {
                return false;
            }

            if (rejectNumericLeadingZeros
                && identifier.Length > 1
                && identifier[0] == '0'
                && identifier.All(char.IsAsciiDigit))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsIdentifierCharacter(char value) =>
        char.IsAsciiLetterOrDigit(value) || value == '-';

    private static int ComparePreReleaseIdentifier(string left, string right)
    {
        var leftNumeric = left.All(char.IsAsciiDigit);
        var rightNumeric = right.All(char.IsAsciiDigit);
        if (leftNumeric && rightNumeric)
        {
            var lengthComparison = left.Length.CompareTo(right.Length);
            return lengthComparison != 0
                ? lengthComparison
                : string.CompareOrdinal(left, right);
        }

        if (leftNumeric != rightNumeric)
        {
            return leftNumeric ? -1 : 1;
        }

        return string.CompareOrdinal(left, right);
    }
}
