using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ic.NugetFlow;

/// <summary>
/// Keep a Changelog helpers: Unreleased inspection and version cuts.
/// </summary>
public static partial class ChangelogService
{
    public static bool UnreleasedHasBullets(NugetFlowOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!File.Exists(options.ChangelogPath))
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"File not found: {options.ChangelogPath}"));
        }

        var text = File.ReadAllText(options.ChangelogPath);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var unreleasedIndex = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Equals(options.UnreleasedSectionHeading, StringComparison.Ordinal))
            {
                unreleasedIndex = i;
                break;
            }
        }

        if (unreleasedIndex < 0)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"CHANGELOG has no '{options.UnreleasedSectionHeading}' section."));
        }

        for (var i = unreleasedIndex + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("## [", StringComparison.Ordinal))
            {
                break;
            }

            if (line.TrimStart().StartsWith("- ", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the Unreleased heading and body as a single string (LF newlines), for display.
    /// </summary>
    public static string GetUnreleasedSectionText(NugetFlowOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!File.Exists(options.ChangelogPath))
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"File not found: {options.ChangelogPath}"));
        }

        var text = File.ReadAllText(options.ChangelogPath);
        var lines = SplitLines(text);
        var parsed = ParseChangelog(options, lines);
        var result = new StringBuilder();
        result.Append(options.UnreleasedSectionHeading);
        if (parsed.UnreleasedBody.Length > 0)
        {
            result.Append('\n').Append('\n');
            result.Append(string.Join("\n", parsed.UnreleasedBody));
        }

        return result.ToString();
    }

    public static void Cut(NugetFlowOptions options, string version, string? outputPath = null)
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

        var changelogPath = options.ChangelogPath;
        if (!File.Exists(changelogPath))
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"File not found: {changelogPath}"));
        }

        var targetPath = string.IsNullOrWhiteSpace(outputPath) ? changelogPath : outputPath;
        var text = File.ReadAllText(changelogPath);
        var newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = SplitLines(text);
        var parsed = ParseChangelog(options, lines);
        var date = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var isStableRelease = !options.IsPrereleaseVersionString(version);

        string[] versionBody;
        List<VersionSection> remainingSections;

        if (isStableRelease)
        {
            (versionBody, remainingSections) = ConsolidateRelease(options, parsed, version);
        }
        else
        {
            if (!HasBullets(parsed.UnreleasedBody))
            {
                throw new InvalidOperationException(
                    "Unreleased section has no changelog bullets; refusing to cut an empty prerelease.");
            }

            versionBody = TrimBlankLines(parsed.UnreleasedBody);
            remainingSections = parsed.VersionSections;
        }

        var output = new StringBuilder();
        foreach (var line in parsed.Preamble)
        {
            output.Append(line).Append(newLine);
        }

        output.Append(options.UnreleasedSectionHeading).Append(newLine).Append(newLine);
        output.Append(CultureInfo.InvariantCulture, $"## [{version}] - {date}").Append(newLine);
        if (versionBody.Length > 0)
        {
            output.Append(newLine);
            foreach (var line in versionBody)
            {
                output.Append(line).Append(newLine);
            }
        }

        foreach (var section in remainingSections)
        {
            output.Append(newLine);
            output.Append(section.Heading).Append(newLine);
            if (section.Body.Length > 0)
            {
                output.Append(newLine);
                foreach (var line in section.Body)
                {
                    output.Append(line).Append(newLine);
                }
            }
        }

        var footer = RewriteFooter(options, parsed.Footer, version, isStableRelease);
        if (footer.Count > 0)
        {
            output.Append(newLine);
            foreach (var line in footer)
            {
                output.Append(line).Append(newLine);
            }
        }

        var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(targetPath));
        if (!string.IsNullOrEmpty(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        File.WriteAllText(targetPath, output.ToString());
    }

    private static (string[] VersionBody, List<VersionSection> RemainingSections) ConsolidateRelease(
        NugetFlowOptions options,
        ParsedChangelog parsed,
        string releaseVersion)
    {
        var betaPrefix = releaseVersion + "-" + options.PrereleaseLabel;
        var betaSections = new List<VersionSection>();
        var remaining = new List<VersionSection>();

        foreach (var section in parsed.VersionSections)
        {
            if (TryGetBracketVersion(section.Heading, out var sectionVersion) &&
                sectionVersion.StartsWith(betaPrefix, StringComparison.Ordinal) &&
                IsNumberedPrerelease(options, sectionVersion))
            {
                betaSections.Add(section);
            }
            else
            {
                remaining.Add(section);
            }
        }

        if (betaSections.Count == 0)
        {
            // Direct stable bump (patch / minor / major) with no prerelease train to merge.
            if (!HasBullets(parsed.UnreleasedBody))
            {
                throw new InvalidOperationException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"No '{releaseVersion}-{options.PrereleaseLabel}N' sections to consolidate and Unreleased has no bullets."));
            }

            return (TrimBlankLines(parsed.UnreleasedBody), remaining);
        }

        var bodies = new List<string[]>();
        foreach (var beta in betaSections)
        {
            bodies.Add(TrimBlankLines(beta.Body));
        }

        // Optional Unreleased notes never shipped in a beta (direct release from a prerelease).
        if (HasBullets(parsed.UnreleasedBody))
        {
            bodies.Add(TrimBlankLines(parsed.UnreleasedBody));
        }

        var consolidated = MergeCategoryBodies(options, bodies);
        if (!HasBullets(consolidated))
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Nothing to consolidate into {releaseVersion}: Unreleased and prerelease sections have no bullets."));
        }

        return (consolidated, remaining);
    }

    private static string[] MergeCategoryBodies(NugetFlowOptions options, List<string[]> bodies)
    {
        var categories = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var categoryOrder = new List<string>();

        foreach (var known in options.ChangelogCategories)
        {
            categoryOrder.Add(known);
        }

        foreach (var body in bodies)
        {
            string? currentCategory = null;
            foreach (var line in body)
            {
                if (line.StartsWith("### ", StringComparison.Ordinal))
                {
                    currentCategory = line["### ".Length..].Trim();
                    if (!categories.ContainsKey(currentCategory))
                    {
                        categories[currentCategory] = [];
                        if (!categoryOrder.Exists(c => c.Equals(currentCategory, StringComparison.Ordinal)))
                        {
                            categoryOrder.Add(currentCategory);
                        }
                    }

                    continue;
                }

                if (currentCategory is null)
                {
                    continue;
                }

                if (!line.TrimStart().StartsWith("- ", StringComparison.Ordinal))
                {
                    continue;
                }

                var bullets = categories[currentCategory];
                if (!bullets.Exists(b => b.Equals(line, StringComparison.Ordinal)))
                {
                    bullets.Add(line);
                }
            }
        }

        var merged = new List<string>();
        foreach (var category in categoryOrder)
        {
            if (!categories.TryGetValue(category, out var bullets) || bullets.Count == 0)
            {
                continue;
            }

            if (merged.Count > 0)
            {
                merged.Add(string.Empty);
            }

            merged.Add("### " + category);
            merged.Add(string.Empty);
            merged.AddRange(bullets);
        }

        return [.. merged];
    }

    private static List<string> RewriteFooter(
        NugetFlowOptions options,
        string[] footer,
        string version,
        bool isStableRelease)
    {
        if (footer.Length == 0)
        {
            return [];
        }

        var result = new List<string>();
        var betaPrefix = version + "-" + options.PrereleaseLabel;
        var sawUnreleased = false;
        var sawVersion = false;
        var tagPrefix = options.GitTagPrefix;

        foreach (var line in footer)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var linkMatch = FooterLinkRegex().Match(line);
            if (!linkMatch.Success)
            {
                result.Add(line);
                continue;
            }

            var label = linkMatch.Groups[1].Value;
            if (label.Equals(options.UnreleasedLabel, StringComparison.Ordinal))
            {
                result.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"[{options.UnreleasedLabel}]: {options.ChangelogCompareLinkPrefix}{tagPrefix}{version}...HEAD"));
                sawUnreleased = true;
                continue;
            }

            if (label.Equals(version, StringComparison.Ordinal))
            {
                result.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"[{version}]: {options.ChangelogTagLinkPrefix}{tagPrefix}{version}"));
                sawVersion = true;
                continue;
            }

            if (isStableRelease &&
                label.StartsWith(betaPrefix, StringComparison.Ordinal) &&
                IsNumberedPrerelease(options, label))
            {
                continue;
            }

            result.Add(line);
        }

        if (!sawUnreleased)
        {
            result.Insert(
                0,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"[{options.UnreleasedLabel}]: {options.ChangelogCompareLinkPrefix}{tagPrefix}{version}...HEAD"));
        }

        if (!sawVersion)
        {
            var insertAt = Math.Min(1, result.Count);
            result.Insert(
                insertAt,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"[{version}]: {options.ChangelogTagLinkPrefix}{tagPrefix}{version}"));
        }

        return result;
    }

    private static ParsedChangelog ParseChangelog(NugetFlowOptions options, string[] lines)
    {
        var unreleasedIndex = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Equals(options.UnreleasedSectionHeading, StringComparison.Ordinal))
            {
                unreleasedIndex = i;
                break;
            }
        }

        if (unreleasedIndex < 0)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"CHANGELOG has no '{options.UnreleasedSectionHeading}' section."));
        }

        var preamble = lines[..unreleasedIndex];

        var footerStart = lines.Length;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!FooterLinkRegex().IsMatch(lines[i]))
            {
                continue;
            }

            var trailingLinksOnly = true;
            for (var j = i; j < lines.Length; j++)
            {
                if (!string.IsNullOrWhiteSpace(lines[j]) && !FooterLinkRegex().IsMatch(lines[j]))
                {
                    trailingLinksOnly = false;
                    break;
                }
            }

            if (trailingLinksOnly)
            {
                footerStart = i;
                break;
            }
        }

        var sectionStarts = new List<int>();
        for (var i = unreleasedIndex + 1; i < footerStart; i++)
        {
            if (lines[i].StartsWith("## [", StringComparison.Ordinal))
            {
                sectionStarts.Add(i);
            }
        }

        var unreleasedEnd = sectionStarts.Count > 0 ? sectionStarts[0] : footerStart;
        var unreleasedBody = TrimBlankLines(lines[(unreleasedIndex + 1)..unreleasedEnd]);

        var sections = new List<VersionSection>();
        for (var s = 0; s < sectionStarts.Count; s++)
        {
            var start = sectionStarts[s];
            var end = s + 1 < sectionStarts.Count ? sectionStarts[s + 1] : footerStart;
            sections.Add(new VersionSection(lines[start], TrimBlankLines(lines[(start + 1)..end])));
        }

        var footer = footerStart < lines.Length
            ? TrimBlankLines(lines[footerStart..])
            : [];

        return new ParsedChangelog(preamble, unreleasedBody, sections, footer);
    }

    private static bool IsNumberedPrerelease(NugetFlowOptions options, string version)
    {
        var pattern = string.Create(
            CultureInfo.InvariantCulture,
            $"^\\d+\\.\\d+\\.\\d+-{Regex.Escape(options.PrereleaseLabel)}\\d+$");
        return Regex.IsMatch(version, pattern, RegexOptions.CultureInvariant);
    }

    private static bool TryGetBracketVersion(string heading, out string version)
    {
        var match = SectionHeadingRegex().Match(heading);
        if (!match.Success)
        {
            version = string.Empty;
            return false;
        }

        version = match.Groups[1].Value;
        return true;
    }

    private static bool HasBullets(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            if (line.TrimStart().StartsWith("- ", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string[] SplitLines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length > 0 && lines[^1].Length == 0)
        {
            return lines[..^1];
        }

        return lines;
    }

    private static string[] TrimBlankLines(string[] lines)
    {
        var start = 0;
        while (start < lines.Length && string.IsNullOrWhiteSpace(lines[start]))
        {
            start++;
        }

        var end = lines.Length;
        while (end > start && string.IsNullOrWhiteSpace(lines[end - 1]))
        {
            end--;
        }

        return lines[start..end];
    }

    [GeneratedRegex(@"^## \[([^\]]+)\](?:\s+-\s+.*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex SectionHeadingRegex();

    [GeneratedRegex(@"^\[([^\]]+)\]:\s+\S+", RegexOptions.CultureInvariant)]
    private static partial Regex FooterLinkRegex();

    private sealed record VersionSection(string Heading, string[] Body);

    private sealed record ParsedChangelog(
        string[] Preamble,
        string[] UnreleasedBody,
        List<VersionSection> VersionSections,
        string[] Footer);
}
