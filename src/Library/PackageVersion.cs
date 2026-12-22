using System.Globalization;
using System.Text.RegularExpressions;

namespace Ic.NugetFlow;

/// <summary>
/// SemVer core version with an optional numbered prerelease (e.g. 1.2.3 or 1.2.3-beta01).
/// </summary>
public readonly record struct PackageVersion(int Major, int Minor, int Patch, int? PrereleaseNumber)
    : IComparable<PackageVersion>
{
    public static PackageVersion Zero { get; } = new(0, 0, 0, PrereleaseNumber: null);

    public VersionKind Kind
    {
        get
        {
            if (PrereleaseNumber is null)
            {
                return VersionKind.Release;
            }

            if (Minor == 0 && Patch == 0)
            {
                return VersionKind.MajorPrerelease;
            }

            if (Patch == 0)
            {
                return VersionKind.MinorPrerelease;
            }

            return VersionKind.PatchPrerelease;
        }
    }

    public static bool operator <(PackageVersion left, PackageVersion right) => left.CompareTo(right) < 0;

    public static bool operator <=(PackageVersion left, PackageVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >(PackageVersion left, PackageVersion right) => left.CompareTo(right) > 0;

    public static bool operator >=(PackageVersion left, PackageVersion right) => left.CompareTo(right) >= 0;

    public static bool TryParse(string text, string prereleaseLabel, out PackageVersion version)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(prereleaseLabel);
        version = default;

        var pattern = string.Create(
            CultureInfo.InvariantCulture,
            $"^(\\d+)\\.(\\d+)\\.(\\d+)(?:-{Regex.Escape(prereleaseLabel)}(\\d+))?$");
        var match = Regex.Match(text.Trim(), pattern, RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return false;
        }

        var major = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var minor = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var patch = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        int? prerelease = null;
        if (match.Groups[4].Success)
        {
            prerelease = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
        }

        version = new PackageVersion(major, minor, patch, prerelease);
        return true;
    }

    public int CompareTo(PackageVersion other)
    {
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

        // 1.0.0 > 1.0.0-labelNN
        if (PrereleaseNumber is null && other.PrereleaseNumber is null)
        {
            return 0;
        }

        if (PrereleaseNumber is null)
        {
            return 1;
        }

        if (other.PrereleaseNumber is null)
        {
            return -1;
        }

        return PrereleaseNumber.Value.CompareTo(other.PrereleaseNumber.Value);
    }

    public string ToDisplayString(string prereleaseLabel, int prereleaseNumberMinDigits)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prereleaseLabel);
        ArgumentOutOfRangeException.ThrowIfNegative(prereleaseNumberMinDigits);

        var core = string.Create(
            CultureInfo.InvariantCulture,
            $"{Major}.{Minor}.{Patch}");
        if (PrereleaseNumber is null)
        {
            return core;
        }

        var numberText = prereleaseNumberMinDigits > 0
            ? PrereleaseNumber.Value.ToString(
                "D" + prereleaseNumberMinDigits.ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture)
            : PrereleaseNumber.Value.ToString(CultureInfo.InvariantCulture);

        return string.Create(CultureInfo.InvariantCulture, $"{core}-{prereleaseLabel}{numberText}");
    }
}
