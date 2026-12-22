using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Ic.NugetFlow;

/// <summary>
/// Applies SemVer publish operations and resolves the current package version.
/// </summary>
public static class VersionCalculator
{
    public static bool TryApplyOperation(
        NugetFlowOptions options,
        PackageVersion current,
        string operation,
        out PackageVersion next,
        [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(options);
        next = default;
        error = null;

        if (string.IsNullOrWhiteSpace(operation) ||
            !SemVerOperations.All.Contains(operation, StringComparer.Ordinal))
        {
            error = string.Create(
                CultureInfo.InvariantCulture,
                $"Unknown operation '{operation}'. Expected one of: {string.Join(", ", SemVerOperations.All)}.");
            return false;
        }

        var kind = current.Kind;
        PackageVersion? result = (kind, operation, current.PrereleaseNumber) switch
        {
            (VersionKind.Release, SemVerOperations.PatchPrerelease, _) =>
                new PackageVersion(current.Major, current.Minor, current.Patch + 1, 1),
            (VersionKind.Release, SemVerOperations.Patch, _) =>
                new PackageVersion(current.Major, current.Minor, current.Patch + 1, PrereleaseNumber: null),
            (VersionKind.Release, SemVerOperations.MinorPrerelease, _) =>
                new PackageVersion(current.Major, current.Minor + 1, 0, 1),
            (VersionKind.Release, SemVerOperations.MajorPrerelease, _) =>
                new PackageVersion(current.Major + 1, 0, 0, 1),
            (VersionKind.Release, SemVerOperations.Minor, _) =>
                new PackageVersion(current.Major, current.Minor + 1, 0, PrereleaseNumber: null),
            (VersionKind.Release, SemVerOperations.Major, _) =>
                new PackageVersion(current.Major + 1, 0, 0, PrereleaseNumber: null),

            (VersionKind.PatchPrerelease, SemVerOperations.Prerelease, { } n) =>
                new PackageVersion(current.Major, current.Minor, current.Patch, n + 1),
            (VersionKind.PatchPrerelease, SemVerOperations.PromoteMinor, _) =>
                new PackageVersion(current.Major, current.Minor + 1, 0, 1),
            (VersionKind.PatchPrerelease, SemVerOperations.PromoteMajor, _) =>
                new PackageVersion(current.Major + 1, 0, 0, 1),
            (VersionKind.PatchPrerelease, SemVerOperations.Release, _) =>
                new PackageVersion(current.Major, current.Minor, current.Patch, PrereleaseNumber: null),

            (VersionKind.MinorPrerelease, SemVerOperations.Prerelease, { } n) =>
                new PackageVersion(current.Major, current.Minor, 0, n + 1),
            (VersionKind.MinorPrerelease, SemVerOperations.PromoteMajor, _) =>
                new PackageVersion(current.Major + 1, 0, 0, 1),
            (VersionKind.MinorPrerelease, SemVerOperations.Release, _) =>
                new PackageVersion(current.Major, current.Minor, 0, PrereleaseNumber: null),

            (VersionKind.MajorPrerelease, SemVerOperations.Prerelease, { } n) =>
                new PackageVersion(current.Major, 0, 0, n + 1),
            (VersionKind.MajorPrerelease, SemVerOperations.Release, _) =>
                new PackageVersion(current.Major, 0, 0, PrereleaseNumber: null),

            _ => null,
        };

        if (result is not { } applied)
        {
            error = string.Create(
                CultureInfo.InvariantCulture,
                $"Operation '{operation}' is not allowed when the current version is {options.FormatVersion(current)} ({kind}).");
            return false;
        }

        next = applied;
        return true;
    }

    public static async Task<PackageVersion> ResolveCurrentVersionAsync(
        NugetFlowOptions options,
        HttpClient httpClient,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);

        var nuget = await NuGetVersionClient.GetLatestAsync(options, httpClient, cancellationToken)
            .ConfigureAwait(false);
        var tag = await GitTagVersionReader.GetLatestAsync(options, cancellationToken)
            .ConfigureAwait(false);

        return (nuget, tag) switch
        {
            (null, null) => PackageVersion.Zero,
            (null, { } tagVersion) => tagVersion,
            ({ } nugetVersion, null) => nugetVersion,
            ({ } nugetVersion, { } tagVersion) =>
                nugetVersion.CompareTo(tagVersion) >= 0 ? nugetVersion : tagVersion,
        };
    }
}
