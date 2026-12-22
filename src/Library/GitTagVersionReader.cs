namespace Ic.NugetFlow;

/// <summary>
/// Reads SemVer versions from local git tags.
/// </summary>
public static class GitTagVersionReader
{
    public static async Task<PackageVersion?> GetLatestAsync(
        NugetFlowOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var pattern = options.GitTagPrefix + "*";
        var (exitCode, stdout) = await ProcessRunner
            .RunCaptureAsync("git", ["tag", "-l", pattern], cancellationToken)
            .ConfigureAwait(false);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            return null;
        }

        var prefix = options.GitTagPrefix;
        PackageVersion? best = null;
        foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var tag = line.Trim();
            if (!tag.StartsWith(prefix, StringComparison.Ordinal) || tag.Length <= prefix.Length)
            {
                continue;
            }

            if (!options.TryParseVersion(tag[prefix.Length..], out var parsed))
            {
                continue;
            }

            if (best is null || parsed.CompareTo(best.Value) > 0)
            {
                best = parsed;
            }
        }

        return best;
    }
}
