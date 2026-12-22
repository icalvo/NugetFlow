using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Ic.NugetFlow;

/// <summary>
/// Reads the latest package version from a NuGet v3 flat container.
/// </summary>
public static class NuGetVersionClient
{
    public static async Task<PackageVersion?> GetLatestAsync(
        NugetFlowOptions options,
        HttpClient httpClient,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);

        var packageIdLower = ToFlatContainerToken(options.PackageId);
        var indexUrl = string.Create(
            CultureInfo.InvariantCulture,
            $"{options.NuGetFlatContainerBase.TrimEnd('/')}/{packageIdLower}/index.json");

        using var response = await httpClient.GetAsync(new Uri(indexUrl), cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("versions", out var versions) ||
                versions.ValueKind != JsonValueKind.Array ||
                versions.GetArrayLength() == 0)
            {
                return null;
            }

            var latestRaw = versions[versions.GetArrayLength() - 1].GetString();
            if (string.IsNullOrWhiteSpace(latestRaw))
            {
                throw new InvalidOperationException("NuGet versions index contained an empty version entry.");
            }

            if (!options.TryParseVersion(latestRaw, out var parsed))
            {
                throw new InvalidOperationException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Latest NuGet version '{latestRaw}' does not match X.Y.Z or X.Y.Z-{options.PrereleaseLabel}N."));
            }

            return parsed;
        }
    }

    public static async Task<bool> WaitUntilAvailableAsync(
        NugetFlowOptions options,
        string packageVersion,
        HttpClient httpClient,
        TimeSpan timeout,
        TimeSpan pollInterval,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageVersion);
        ArgumentNullException.ThrowIfNull(httpClient);

        var deadline = DateTimeOffset.UtcNow + timeout;
        var packageIdLower = ToFlatContainerToken(options.PackageId);
        var versionLower = ToFlatContainerToken(packageVersion);
        var nuspecUrl = string.Create(
            CultureInfo.InvariantCulture,
            $"{options.NuGetFlatContainerBase.TrimEnd('/')}/{packageIdLower}/{versionLower}/{packageIdLower}.nuspec");

        var attempt = 0;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            attempt++;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, new Uri(nuspecUrl));
                using var response = await httpClient
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.OK)
                {
                    log?.Invoke(string.Create(CultureInfo.InvariantCulture, $"Indexed after {attempt} check(s)."));
                    return true;
                }

                log?.Invoke(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Not available yet (HTTP {(int)response.StatusCode}); retrying in {pollInterval.TotalSeconds:0}s..."));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                log?.Invoke(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"NuGet check failed ({ex.Message}); retrying in {pollInterval.TotalSeconds:0}s..."));
            }

            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining < pollInterval ? remaining : pollInterval, cancellationToken)
                .ConfigureAwait(false);
        }

        return false;
    }

    internal static string ToFlatContainerToken(string value) =>
        string.Create(value.Length, value, static (span, s) =>
        {
            for (var i = 0; i < s.Length; i++)
            {
                span[i] = char.ToLowerInvariant(s[i]);
            }
        });
}
