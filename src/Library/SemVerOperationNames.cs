namespace Ic.NugetFlow;

/// <summary>
/// Names of SemVer publish operations. Defaults match the historical Publish.cs vocabulary.
/// </summary>
public sealed class SemVerOperationNames
{
    public required string PatchPrerelease { get; init; }

    public required string Patch { get; init; }

    public required string MinorPrerelease { get; init; }

    public required string MajorPrerelease { get; init; }

    /// <summary>Increment the numbered prerelease (default operation name: "prerelease").</summary>
    public required string IncrementPrerelease { get; init; }

    public required string Minor { get; init; }

    public required string Major { get; init; }

    public required string Release { get; init; }

    public IReadOnlyList<string> All =>
    [
        PatchPrerelease,
        Patch,
        MinorPrerelease,
        MajorPrerelease,
        IncrementPrerelease,
        Minor,
        Major,
        Release,
    ];

    public static SemVerOperationNames CreateDefault() =>
        new()
        {
            PatchPrerelease = "patch-prerelease",
            Patch = "patch",
            MinorPrerelease = "minor-prerelease",
            MajorPrerelease = "major-prerelease",
            IncrementPrerelease = "prerelease",
            Minor = "minor",
            Major = "major",
            Release = "release",
        };
}
