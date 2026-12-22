using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Ic.NugetFlow;

/// <summary>
/// Loads <see cref="NugetFlowOptions"/> from a JSON config file and optional CLI overrides.
/// </summary>
public static class NugetFlowOptionsLoader
{
    public const string DefaultConfigFileName = ".nugetflow.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static NugetFlowOptions Load(string? configPath, IReadOnlyDictionary<string, string> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);

        var path = string.IsNullOrWhiteSpace(configPath) ? DefaultConfigFileName : configPath;
        NugetFlowConfigDocument? document = null;
        if (File.Exists(path))
        {
            var json = File.ReadAllText(path);
            document = JsonSerializer.Deserialize<NugetFlowConfigDocument>(json, JsonOptions);
        }
        else if (!string.IsNullOrWhiteSpace(configPath))
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"Config file not found: {path}"));
        }

        document ??= new NugetFlowConfigDocument();

        string Require(string key, string? fromFile, string? defaultValue = null)
        {
            if (overrides.TryGetValue(key, out var fromFlag) && !string.IsNullOrWhiteSpace(fromFlag))
            {
                return fromFlag.Trim();
            }

            if (!string.IsNullOrWhiteSpace(fromFile))
            {
                return fromFile.Trim();
            }

            if (!string.IsNullOrWhiteSpace(defaultValue))
            {
                return defaultValue.Trim();
            }

            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Missing required option '{key}'. Set it in {DefaultConfigFileName} or pass --{ToKebabCase(key)}."));
        }

        string? Optional(string key, string? fromFile, string? defaultValue = null)
        {
            if (overrides.TryGetValue(key, out var fromFlag) && !string.IsNullOrWhiteSpace(fromFlag))
            {
                return fromFlag.Trim();
            }

            if (!string.IsNullOrWhiteSpace(fromFile))
            {
                return fromFile.Trim();
            }

            return defaultValue;
        }

        var defaults = SemVerOperationNames.CreateDefault();
        var opsDoc = document.Operations;
        var operations = new SemVerOperationNames
        {
            PatchPrerelease = Optional("operations.patchPrerelease", opsDoc?.PatchPrerelease, defaults.PatchPrerelease)
                ?? defaults.PatchPrerelease,
            Patch = Optional("operations.patch", opsDoc?.Patch, defaults.Patch) ?? defaults.Patch,
            MinorPrerelease = Optional("operations.minorPrerelease", opsDoc?.MinorPrerelease, defaults.MinorPrerelease)
                ?? defaults.MinorPrerelease,
            MajorPrerelease = Optional("operations.majorPrerelease", opsDoc?.MajorPrerelease, defaults.MajorPrerelease)
                ?? defaults.MajorPrerelease,
            IncrementPrerelease = Optional(
                "operations.incrementPrerelease",
                opsDoc?.IncrementPrerelease,
                defaults.IncrementPrerelease) ?? defaults.IncrementPrerelease,
            Minor = Optional("operations.minor", opsDoc?.Minor, defaults.Minor) ?? defaults.Minor,
            Major = Optional("operations.major", opsDoc?.Major, defaults.Major) ?? defaults.Major,
            Release = Optional("operations.release", opsDoc?.Release, defaults.Release) ?? defaults.Release,
        };

        var minDigitsText = Optional(
            "prereleaseNumberMinDigits",
            document.PrereleaseNumberMinDigits?.ToString(CultureInfo.InvariantCulture),
            "2");
        if (!int.TryParse(minDigitsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minDigits) ||
            minDigits < 0)
        {
            throw new InvalidOperationException("prereleaseNumberMinDigits must be a non-negative integer.");
        }

        IReadOnlyList<string> categories;
        if (overrides.TryGetValue("changelogCategories", out var catsFlag) && !string.IsNullOrWhiteSpace(catsFlag))
        {
            categories = catsFlag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        else if (document.ChangelogCategories is { Count: > 0 })
        {
            categories = document.ChangelogCategories;
        }
        else
        {
            categories =
            [
                "Added",
                "Changed",
                "Deprecated",
                "Removed",
                "Fixed",
                "Security",
            ];
        }

        return new NugetFlowOptions
        {
            PackageId = Require("packageId", document.PackageId),
            ChangelogPath = Require("changelogPath", document.ChangelogPath, "CHANGELOG.md"),
            CsprojPath = Require("csprojPath", document.CsprojPath),
            PrereleaseLabel = Require("prereleaseLabel", document.PrereleaseLabel, "beta"),
            PrereleaseNumberMinDigits = minDigits,
            Operations = operations,
            NuGetFlatContainerBase = Require(
                "nuGetFlatContainerBase",
                document.NuGetFlatContainerBase,
                "https://api.nuget.org/v3-flatcontainer"),
            WorkflowFile = Require("workflowFile", document.WorkflowFile, "publish.yml"),
            ChangelogCompareLinkPrefix = Require(
                "changelogCompareLinkPrefix",
                document.ChangelogCompareLinkPrefix),
            ChangelogTagLinkPrefix = Require(
                "changelogTagLinkPrefix",
                document.ChangelogTagLinkPrefix),
            UnreleasedSectionHeading = Require(
                "unreleasedSectionHeading",
                document.UnreleasedSectionHeading,
                "## [Unreleased]"),
            UnreleasedLabel = Require("unreleasedLabel", document.UnreleasedLabel, "Unreleased"),
            ChangelogCategories = categories,
            GitTagPrefix = Require("gitTagPrefix", document.GitTagPrefix, "v"),
        };
    }

    /// <summary>
    /// Parses leading <c>--key value</c> / <c>--key=value</c> flags; remainder is verb + args.
    /// </summary>
    public static (Dictionary<string, string> Overrides, string? ConfigPath, string[] Remainder) ParseCliFlags(
        string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? configPath = null;
        var i = 0;
        while (i < args.Length)
        {
            var arg = args[i];
            if (arg is "-h" or "--help")
            {
                break;
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                break;
            }

            string name;
            string? value;
            var eq = arg.IndexOf('=', StringComparison.Ordinal);
            if (eq > 2)
            {
                name = arg[2..eq];
                value = arg[(eq + 1)..];
                i++;
            }
            else
            {
                name = arg[2..];
                if (i + 1 >= args.Length || args[i + 1].StartsWith('-', StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        string.Create(CultureInfo.InvariantCulture, $"Flag '--{name}' requires a value."));
                }

                value = args[i + 1];
                i += 2;
            }

            if (name.Equals("config", StringComparison.OrdinalIgnoreCase))
            {
                configPath = value;
                continue;
            }

            overrides[ToCamelCaseKey(name)] = value;
        }

        return (overrides, configPath, args[i..]);
    }

    private static string ToKebabCase(string camelOrDotted)
    {
        var sb = new StringBuilder(camelOrDotted.Length + 8);
        foreach (var ch in camelOrDotted)
        {
            if (ch == '.')
            {
                sb.Append('-');
            }
            else if (char.IsUpper(ch))
            {
                if (sb.Length > 0 && sb[^1] != '-')
                {
                    sb.Append('-');
                }

                sb.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static string ToCamelCaseKey(string kebab)
    {
        // package-id -> packageId; operations-patch-prerelease -> operations.patchPrerelease (first segment dotted)
        var parts = kebab.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return kebab;
        }

        // Known nested operations.* flags: --operations-patch-prerelease
        if (parts[0].Equals("operations", StringComparison.OrdinalIgnoreCase) && parts.Length > 1)
        {
            var rest = new StringBuilder(parts[1]);
            for (var p = 2; p < parts.Length; p++)
            {
                rest.Append(char.ToUpperInvariant(parts[p][0]));
                if (parts[p].Length > 1)
                {
                    rest.Append(parts[p].AsSpan(1));
                }
            }

            return "operations." + rest;
        }

        var sb = new StringBuilder(parts[0]);
        for (var p = 1; p < parts.Length; p++)
        {
            sb.Append(char.ToUpperInvariant(parts[p][0]));
            if (parts[p].Length > 1)
            {
                sb.Append(parts[p].AsSpan(1));
            }
        }

        return sb.ToString();
    }
}
