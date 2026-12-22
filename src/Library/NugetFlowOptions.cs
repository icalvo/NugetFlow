namespace Ic.NugetFlow;

/// <summary>
/// All configurable strings and paths used by NugetFlow operations.
/// </summary>
public sealed class NugetFlowOptions
{
    public required string PackageId { get; init; }

    public required string ChangelogPath { get; init; }

    public required string CsprojPath { get; init; }

    /// <summary>Prerelease label embedded in versions (e.g. "beta" → 1.0.0-beta01).</summary>
    public required string PrereleaseLabel { get; init; }

    /// <summary>Minimum digit width for the prerelease number (e.g. 2 → beta01).</summary>
    public int PrereleaseNumberMinDigits { get; init; } = 2;

    public required SemVerOperationNames Operations { get; init; }

    public required string NuGetFlatContainerBase { get; init; }

    public required string WorkflowFile { get; init; }

    /// <summary>Prefix for Keep a Changelog compare links (e.g. https://github.com/org/repo/compare/).</summary>
    public required string ChangelogCompareLinkPrefix { get; init; }

    /// <summary>Prefix for Keep a Changelog tag links (e.g. https://github.com/org/repo/releases/tag/).</summary>
    public required string ChangelogTagLinkPrefix { get; init; }

    /// <summary>Keep a Changelog section heading for unreleased work, including "## […]" form.</summary>
    public required string UnreleasedSectionHeading { get; init; }

    /// <summary>Label inside the unreleased heading brackets (used in footer links).</summary>
    public required string UnreleasedLabel { get; init; }

    public required IReadOnlyList<string> ChangelogCategories { get; init; }

    /// <summary>Git tag prefix before the version (e.g. "v" → v1.2.3).</summary>
    public required string GitTagPrefix { get; init; }

    public string FormatVersion(PackageVersion version) =>
        version.ToDisplayString(PrereleaseLabel, PrereleaseNumberMinDigits);

    public bool TryParseVersion(string text, out PackageVersion version) =>
        PackageVersion.TryParse(text, PrereleaseLabel, out version);

    public bool IsPrereleaseVersionString(string version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.Contains('-' + PrereleaseLabel, StringComparison.Ordinal);
    }
}
