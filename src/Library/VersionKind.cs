namespace Ic.NugetFlow;

/// <summary>
/// Classification of a core SemVer version with an optional numbered prerelease.
/// </summary>
public enum VersionKind
{
    Release,
    PatchPrerelease,
    MinorPrerelease,
    MajorPrerelease,
}
