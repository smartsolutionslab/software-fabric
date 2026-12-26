using System.Globalization;

namespace Fabric.Core.Generation;

/// <summary>
/// The generator's SemVer versions as ADR-0021 compares them: by major, minor and patch, and a pre-release such as
/// <c>0.13.0-dev</c> before the release it leads to. Build metadata is not compared.
/// </summary>
public static class Releases
{
    /// <summary>Whether <paramref name="version"/> comes before <paramref name="release"/>.</summary>
    public static bool IsBefore(string version, string release)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(release);

        var (number, prerelease) = Parse(version);
        var (releaseNumber, releasePrerelease) = Parse(release);
        var order = number.CompareTo(releaseNumber);
        return order < 0 || (order == 0 && prerelease && !releasePrerelease);
    }

    /// <summary>Whether <paramref name="version"/> comes after <paramref name="other"/>; one that is no version does not.</summary>
    public static bool IsNewer(string version, string other)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(other);

        return Version.TryParse(version.Split('+', '-')[0], out _) && IsBefore(other, version);
    }

    /// <summary>The minor release after the one <paramref name="version"/> belongs to: <c>0.13.0</c> for <c>0.12.0-dev</c> and <c>0.12.3</c>.</summary>
    public static string NextMinor(string version)
    {
        ArgumentNullException.ThrowIfNull(version);

        var (number, _) = Parse(version);
        return string.Create(CultureInfo.InvariantCulture, $"{number.Major}.{number.Minor + 1}.0");
    }

    private static (Version Number, bool Prerelease) Parse(string version)
    {
        var withoutMetadata = version.Split('+', 2)[0];
        var parts = withoutMetadata.Split('-', 2);
        return (Version.Parse(parts[0]), parts.Length == 2);
    }
}
