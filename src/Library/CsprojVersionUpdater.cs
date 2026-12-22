using System.Globalization;
using System.Text.RegularExpressions;

namespace Ic.NugetFlow;

/// <summary>
/// Updates the first &lt;Version&gt; element in a csproj.
/// </summary>
public static partial class CsprojVersionUpdater
{
    public static void SetVersion(NugetFlowOptions options, string version)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        if (!options.TryParseVersion(version, out _))
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Version '{version}' does not match X.Y.Z or X.Y.Z-{options.PrereleaseLabel}N."));
        }

        var csprojPath = options.CsprojPath;
        if (!File.Exists(csprojPath))
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"File not found: {csprojPath}"));
        }

        var text = File.ReadAllText(csprojPath);
        if (!CsprojVersionRegex().IsMatch(text))
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Could not find a <Version>...</Version> element in {csprojPath}."));
        }

        var updated = CsprojVersionRegex().Replace(
            text,
            match => string.Concat(match.Groups[1].Value, version, match.Groups[2].Value),
            count: 1);

        File.WriteAllText(csprojPath, updated);
    }

    [GeneratedRegex(@"(<Version>)[^<]+(</Version>)", RegexOptions.CultureInvariant)]
    private static partial Regex CsprojVersionRegex();
}
