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
        Minor,
        Major,
        Release,
    ];
}
