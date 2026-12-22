namespace Ic.NugetFlow;

/// <summary>
/// Fixed SemVer publish operation names used by the CLI, Action, and version calculator.
/// </summary>
public static class SemVerOperations
{
    public const string PatchPrerelease = "patch-prerelease";
    public const string Patch = "patch";
    public const string MinorPrerelease = "minor-prerelease";
    public const string MajorPrerelease = "major-prerelease";
    public const string Prerelease = "prerelease";
    public const string PromoteMinor = "promote-minor";
    public const string PromoteMajor = "promote-major";
    public const string Minor = "minor";
    public const string Major = "major";
    public const string Release = "release";

    public static IReadOnlyList<string> All { get; } =
    [
        PatchPrerelease,
        Patch,
        MinorPrerelease,
        MajorPrerelease,
        Prerelease,
        PromoteMinor,
        PromoteMajor,
        Minor,
        Major,
        Release,
    ];

    /// <summary>
    /// Direct stable minor/major bump from a release (skips a prerelease train).
    /// </summary>
    public static bool IsDirectStableBump(string operation) =>
        operation is Minor or Major;

    /// <summary>
    /// Stable <c>release</c> while Unreleased still has bullets (notes never cut into a beta).
    /// </summary>
    public static bool IsReleaseWithUnreleasedMaterial(string operation, bool unreleasedHasBullets)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation.Equals(Release, StringComparison.Ordinal) && unreleasedHasBullets;
    }
    /// <summary>
    /// Human-readable label for interactive prompts: description plus <c>[operation]</c>.
    /// </summary>
    public static string GetDisplayLabel(string operation) =>
        operation switch
        {
            PatchPrerelease => "Start next patch as prerelease [patch-prerelease]",
            Patch => "Ship next patch release [patch]",
            MinorPrerelease => "Start next minor as prerelease [minor-prerelease]",
            MajorPrerelease => "Start next major as prerelease [major-prerelease]",
            Prerelease => "Bump prerelease number [prerelease]",
            PromoteMinor => "Promote to minor prerelease [promote-minor]",
            PromoteMajor => "Promote to major prerelease [promote-major]",
            Minor => "Ship next minor release [minor]",
            Major => "Ship next major release [major]",
            Release => "Promote to stable release [release]",
            _ => operation,
        };
}
