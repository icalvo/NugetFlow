using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

return CutChangelogApp.Run(args);

internal static partial class CutChangelogApp
{
    private const string ChangelogPath = "CHANGELOG.md";
    private const string RepoCompareBase = "https://github.com/icalvo/NugetFlow/compare/";
    private const string RepoTagBase = "https://github.com/icalvo/NugetFlow/releases/tag/";

    private static readonly string[] CategoryOrder =
    [
        "Added",
        "Changed",
        "Deprecated",
        "Removed",
        "Fixed",
        "Security",
    ];

    public static int Run(string[] args)
    {
        if (args.Length is < 1 or > 2 ||
            string.IsNullOrWhiteSpace(args[0]) ||
            args[0] is "-h" or "--help")
        {
            Console.Error.WriteLine(
                "Usage: dotnet run --file CutChangelog.cs -- <version> [output-file]");
            return args.Length == 1 && args[0] is "-h" or "--help" ? 0 : 1;
        }

        var version = args[0].Trim();
        if (!VersionRegex().IsMatch(version))
        {
            Console.Error.WriteLine(
                $"Version '{version}' does not match X.Y.Z or X.Y.Z-betaNN.");
            return 1;
        }

        var outputPath = args.Length == 2 && !string.IsNullOrWhiteSpace(args[1])
            ? args[1].Trim()
            : ChangelogPath;

        try
        {
            CutChangelog(version, outputPath);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        if (outputPath.Equals(ChangelogPath, StringComparison.Ordinal))
        {
            Console.WriteLine($"Updated CHANGELOG for {version}.");
        }
        else
        {
            Console.WriteLine($"Wrote CHANGELOG for {version} to {outputPath}.");
        }

        return 0;
    }

    private static void CutChangelog(string version, string outputPath)
    {
        if (!File.Exists(ChangelogPath))
        {
            throw new InvalidOperationException($"File not found: {ChangelogPath}");
        }

        var text = File.ReadAllText(ChangelogPath);
        var newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = SplitLines(text);
        var parsed = ParseChangelog(lines);
        var date = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var isStableRelease = !version.Contains("-beta", StringComparison.Ordinal);

        string[] versionBody;
        List<VersionSection> remainingSections;

        if (isStableRelease)
        {
            (versionBody, remainingSections) = ConsolidateRelease(parsed, version);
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

        output.Append("## [Unreleased]").Append(newLine).Append(newLine);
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

        var footer = RewriteFooter(parsed.Footer, version, isStableRelease);
        if (footer.Count > 0)
        {
            output.Append(newLine);
            foreach (var line in footer)
            {
                output.Append(line).Append(newLine);
            }
        }

        var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        File.WriteAllText(outputPath, output.ToString());
    }

    private static (string[] VersionBody, List<VersionSection> RemainingSections) ConsolidateRelease(
        ParsedChangelog parsed,
        string releaseVersion)
    {
        var betaPrefix = releaseVersion + "-beta";
        var betaSections = new List<VersionSection>();
        var remaining = new List<VersionSection>();

        foreach (var section in parsed.VersionSections)
        {
            if (TryGetBracketVersion(section.Heading, out var sectionVersion) &&
                sectionVersion.StartsWith(betaPrefix, StringComparison.Ordinal) &&
                BetaSectionRegex().IsMatch(sectionVersion))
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
            throw new InvalidOperationException(
                $"No '{releaseVersion}-betaNN' sections found to consolidate into {releaseVersion}.");
        }

        if (HasBullets(parsed.UnreleasedBody))
        {
            throw new InvalidOperationException(
                $"Unreleased must be empty for a stable release of {releaseVersion}. " +
                "Publish a new beta that cuts Unreleased, then release that beta.");
        }

        var bodies = new List<string[]>();
        foreach (var beta in betaSections)
        {
            bodies.Add(TrimBlankLines(beta.Body));
        }

        var consolidated = MergeCategoryBodies(bodies);
        if (!HasBullets(consolidated))
        {
            throw new InvalidOperationException(
                $"Nothing to consolidate into {releaseVersion}: Unreleased and beta sections have no bullets.");
        }

        return (consolidated, remaining);
    }

    private static string[] MergeCategoryBodies(List<string[]> bodies)
    {
        var categories = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var categoryOrder = new List<string>();

        foreach (var known in CategoryOrder)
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
                        if (!categoryOrder.Contains(currentCategory, StringComparer.Ordinal))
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
                if (!bullets.Contains(line, StringComparer.Ordinal))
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

    private static List<string> RewriteFooter(string[] footer, string version, bool isStableRelease)
    {
        if (footer.Length == 0)
        {
            return [];
        }

        var result = new List<string>();
        var betaPrefix = version + "-beta";
        var sawUnreleased = false;
        var sawVersion = false;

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
            if (label.Equals("Unreleased", StringComparison.Ordinal))
            {
                result.Add($"[Unreleased]: {RepoCompareBase}v{version}...HEAD");
                sawUnreleased = true;
                continue;
            }

            if (label.Equals(version, StringComparison.Ordinal))
            {
                result.Add($"[{version}]: {RepoTagBase}v{version}");
                sawVersion = true;
                continue;
            }

            if (isStableRelease &&
                label.StartsWith(betaPrefix, StringComparison.Ordinal) &&
                BetaSectionRegex().IsMatch(label))
            {
                // Drop beta links consolidated into the stable release.
                continue;
            }

            result.Add(line);
        }

        if (!sawUnreleased)
        {
            result.Insert(0, $"[Unreleased]: {RepoCompareBase}v{version}...HEAD");
        }

        if (!sawVersion)
        {
            var insertAt = Math.Min(1, result.Count);
            result.Insert(insertAt, $"[{version}]: {RepoTagBase}v{version}");
        }

        return result;
    }

    private static ParsedChangelog ParseChangelog(string[] lines)
    {
        var unreleasedIndex = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Equals("## [Unreleased]", StringComparison.Ordinal))
            {
                unreleasedIndex = i;
                break;
            }
        }

        if (unreleasedIndex < 0)
        {
            throw new InvalidOperationException("CHANGELOG.md has no '## [Unreleased]' section.");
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

    [GeneratedRegex(@"^(\d+)\.(\d+)\.(\d+)(?:-beta(\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionRegex();

    [GeneratedRegex(@"^(\d+)\.(\d+)\.(\d+)-beta(\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex BetaSectionRegex();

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
