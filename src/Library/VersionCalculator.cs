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

        var ops = options.Operations;
        if (string.IsNullOrWhiteSpace(operation) ||
            !ops.All.Contains(operation, StringComparer.Ordinal))
        {
            error = string.Create(
                CultureInfo.InvariantCulture,
                $"Unknown operation '{operation}'. Expected one of: {string.Join(", ", ops.All)}.");
            return false;
        }

        var kind = current.Kind;
        PackageVersion? result = (kind, operation, current.PrereleaseNumber) switch
        {
            (VersionKind.Release, var op, _) when op == ops.PatchPrerelease =>
                new PackageVersion(current.Major, current.Minor, current.Patch + 1, 1),
            (VersionKind.Release, var op, _) when op == ops.Patch =>
                new PackageVersion(current.Major, current.Minor, current.Patch + 1, PrereleaseNumber: null),
            (VersionKind.Release, var op, _) when op == ops.MinorPrerelease =>
                new PackageVersion(current.Major, current.Minor + 1, 0, 1),
            (VersionKind.Release, var op, _) when op == ops.MajorPrerelease =>
                new PackageVersion(current.Major + 1, 0, 0, 1),

            (VersionKind.PatchPrerelease, var op, { } n) when op == ops.IncrementPrerelease =>
                new PackageVersion(current.Major, current.Minor, current.Patch, n + 1),
            (VersionKind.PatchPrerelease, var op, _) when op == ops.Minor =>
                new PackageVersion(current.Major, current.Minor + 1, 0, 1),
            (VersionKind.PatchPrerelease, var op, _) when op == ops.Major =>
                new PackageVersion(current.Major + 1, 0, 0, 1),
            (VersionKind.PatchPrerelease, var op, _) when op == ops.Release =>
                new PackageVersion(current.Major, current.Minor, current.Patch, PrereleaseNumber: null),

            (VersionKind.MinorPrerelease, var op, { } n) when op == ops.IncrementPrerelease =>
                new PackageVersion(current.Major, current.Minor, 0, n + 1),
            (VersionKind.MinorPrerelease, var op, _) when op == ops.Major =>
                new PackageVersion(current.Major + 1, 0, 0, 1),
            (VersionKind.MinorPrerelease, var op, _) when op == ops.Release =>
                new PackageVersion(current.Major, current.Minor, 0, PrereleaseNumber: null),

            (VersionKind.MajorPrerelease, var op, { } n) when op == ops.IncrementPrerelease =>
                new PackageVersion(current.Major, 0, 0, n + 1),
            (VersionKind.MajorPrerelease, var op, _) when op == ops.Release =>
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
