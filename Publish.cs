#:package Spectre.Console

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectre.Console;

return await PublishApp.RunAsync(args).ConfigureAwait(false);

internal static partial class PublishApp
{
    private const string WorkflowFile = "publish.yml";
    private const string PackageId = "Ic.NugetFlow";
    private const string NuGetFlatContainerBase = "https://api.nuget.org/v3-flatcontainer";
    private const string ChangelogPath = "CHANGELOG.md";
    private const string ReleaseOperation = "release";

    private static readonly string[] AllOperations =
    [
        "patch-prerelease",
        "patch",
        "minor-prerelease",
        "major-prerelease",
        "beta",
        "minor",
        "major",
        "release",
    ];

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 1 && args[0] is "-h" or "--help")
        {
            PrintHelp();
            return 0;
        }

        if (args.Length > 1)
        {
            await Console.Error.WriteLineAsync("Too many arguments. See --help.").ConfigureAwait(false);
            return 1;
        }

        PackageVersion current;
        try
        {
            current = await ResolveCurrentVersionAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }

        if (args.Length == 1)
        {
            return RunCiMode(args[0].Trim(), current);
        }

        return await RunInteractiveAsync(current).ConfigureAwait(false);
    }

    private static int RunCiMode(string operation, PackageVersion current)
    {
        if (!TryApplyOperation(current, operation, out var next, out var error))
        {
            Console.Error.WriteLine(error);
            return 1;
        }

        Console.WriteLine(next);
        return 0;
    }

    private static async Task<int> RunInteractiveAsync(PackageVersion current)
    {
        AnsiConsole.MarkupLine($"Current latest: [bold]{current}[/]");

        bool unreleasedHasBullets;
        try
        {
            unreleasedHasBullets = UnreleasedHasBullets();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }

        if (unreleasedHasBullets)
        {
            AnsiConsole.MarkupLine("CHANGELOG [bold]Unreleased[/]: [green]has bullets[/]");
        }
        else
        {
            AnsiConsole.MarkupLine("CHANGELOG [bold]Unreleased[/]: [yellow]empty[/]");
        }

        var choices = new List<OperationChoice>();
        foreach (var operation in AllOperations)
        {
            if (unreleasedHasBullets)
            {
                if (operation.Equals(ReleaseOperation, StringComparison.Ordinal))
                {
                    continue;
                }
            }
            else if (!operation.Equals(ReleaseOperation, StringComparison.Ordinal))
            {
                continue;
            }

            if (TryApplyOperation(current, operation, out var next, out _))
            {
                choices.Add(new OperationChoice(operation, next));
            }
        }

        if (choices.Count == 0)
        {
            if (!unreleasedHasBullets)
            {
                await Console.Error.WriteLineAsync(
                    $"No publish operations available: Unreleased is empty (only '{ReleaseOperation}' is allowed), " +
                    $"but '{ReleaseOperation}' is not valid for current version {current}. " +
                    "Add changelog bullets under Unreleased, then publish a beta or other non-release operation.")
                    .ConfigureAwait(false);
            }
            else
            {
                await Console.Error.WriteLineAsync(
                    $"No publish operations available for current version {current} with a non-empty Unreleased section.")
                    .ConfigureAwait(false);
            }

            return 1;
        }

        var selected = AnsiConsole.Prompt(
            new SelectionPrompt<OperationChoice>()
                .Title("Select publish operation:")
                .UseConverter(static c => $"{c.Operation} → {c.NextVersion}")
                .AddChoices(choices));

        var version = selected.NextVersion.ToString();
        AnsiConsole.MarkupLine($"Publishing [bold]{version}[/] via [bold]{selected.Operation}[/]...");

        var previousRunId = await GetLatestRunIdAsync().ConfigureAwait(false);
        var triggerExit = await RunGhStreamingAsync(
            ["workflow", "run", WorkflowFile, "-f", $"operation={selected.Operation}"]).ConfigureAwait(false);
        if (triggerExit != 0)
        {
            await Console.Error.WriteLineAsync("Failed to trigger workflow.").ConfigureAwait(false);
            return triggerExit;
        }

        Console.WriteLine("Waiting for workflow run to start...");
        var runId = await WaitForNewRunIdAsync(previousRunId).ConfigureAwait(false);
        if (runId is null)
        {
            await Console.Error.WriteLineAsync("Timed out waiting for the workflow run to appear.")
                .ConfigureAwait(false);
            return 1;
        }

        Console.WriteLine($"Watching run {runId}...");
        _ = await RunGhStreamingAsync(
            ["run", "watch", runId.Value.ToString(CultureInfo.InvariantCulture), "--exit-status"])
            .ConfigureAwait(false);

        var outcome = await GetRunOutcomeAsync(runId.Value).ConfigureAwait(false);
        if (outcome is null)
        {
            await Console.Error.WriteLineAsync(
                $"Run {runId} finished, but its outcome could not be retrieved.").ConfigureAwait(false);
            return 1;
        }

        Console.WriteLine();
        Console.WriteLine($"Workflow:   {outcome.DisplayTitle}");
        Console.WriteLine($"Run ID:     {runId}");
        Console.WriteLine($"Status:     {outcome.Status}");
        Console.WriteLine($"Conclusion: {outcome.Conclusion}");
        Console.WriteLine($"URL:        {outcome.Url}");

        if (!string.Equals(outcome.Conclusion, "success", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        Console.WriteLine();
        Console.WriteLine($"Waiting for {PackageId} {version} to be indexed on nuget.org...");
        if (!await WaitForNuGetPackageAsync(version).ConfigureAwait(false))
        {
            await Console.Error.WriteLineAsync(
                $"Timed out waiting for {PackageId} {version} to become available on nuget.org.")
                .ConfigureAwait(false);
            return 1;
        }

        Console.WriteLine($"Package is available: https://www.nuget.org/packages/{PackageId}/{version}");
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine(
            """
            Usage:
              dotnet run --file Publish.cs
                  Interactive: show latest version, pick an allowed operation, trigger publish.yml, wait for NuGet.
              dotnet run --file Publish.cs -- <operation>
                  Print the next version for <operation> (or fail if invalid for the current latest).
              dotnet run --file Publish.cs -- -h|--help

            Operations (state-dependent; invalid ones fail):
              patch-prerelease, patch, minor-prerelease, major-prerelease,
              beta, minor, major, release

            Interactive also filters by CHANGELOG Unreleased:
              non-empty → release hidden; empty → only release shown.

            Current version is SemVer max(NuGet latest, highest v* git tag), or 0.0.0 if none.
            """);
    }

    private static bool UnreleasedHasBullets()
    {
        if (!File.Exists(ChangelogPath))
        {
            throw new InvalidOperationException($"File not found: {ChangelogPath}");
        }

        var text = File.ReadAllText(ChangelogPath);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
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

    private static async Task<PackageVersion> ResolveCurrentVersionAsync()
    {
        var nuget = await GetLatestNuGetVersionAsync().ConfigureAwait(false);
        var tag = await GetLatestGitTagVersionAsync().ConfigureAwait(false);

        return (nuget, tag) switch
        {
            (null, null) => PackageVersion.Zero,
            (null, { } tagVersion) => tagVersion,
            ({ } nugetVersion, null) => nugetVersion,
            ({ } nugetVersion, { } tagVersion) =>
                nugetVersion.CompareTo(tagVersion) >= 0 ? nugetVersion : tagVersion,
        };
    }

    private static async Task<PackageVersion?> GetLatestNuGetVersionAsync()
    {
        var packageIdLower = ToNuGetFlatContainerToken(PackageId);
        var indexUrl = $"{NuGetFlatContainerBase}/{packageIdLower}/index.json";

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var response = await http.GetAsync(new Uri(indexUrl)).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("versions", out var versions) ||
            versions.ValueKind != JsonValueKind.Array ||
            versions.GetArrayLength() == 0)
        {
            return null;
        }

        // Flat-container versions are sorted ascending by NuGet SemVer rules; last is latest.
        var latestRaw = versions[versions.GetArrayLength() - 1].GetString();
        if (string.IsNullOrWhiteSpace(latestRaw))
        {
            throw new InvalidOperationException("NuGet versions index contained an empty version entry.");
        }

        if (!PackageVersion.TryParse(latestRaw, out var parsed))
        {
            throw new InvalidOperationException(
                $"Latest NuGet version '{latestRaw}' does not match X.Y.Z or X.Y.Z-betaNN.");
        }

        return parsed;
    }

    private static async Task<PackageVersion?> GetLatestGitTagVersionAsync()
    {
        var (exitCode, stdout) = await RunGitCaptureAsync(["tag", "-l", "v*"]).ConfigureAwait(false);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            return null;
        }

        PackageVersion? best = null;
        foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var tag = line.Trim();
            if (tag.Length < 2 || tag[0] != 'v')
            {
                continue;
            }

            if (!PackageVersion.TryParse(tag[1..], out var parsed))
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

    private static bool TryApplyOperation(
        PackageVersion current,
        string operation,
        out PackageVersion next,
        [NotNullWhen(false)] out string? error)
    {
        next = default;
        error = null;

        if (string.IsNullOrWhiteSpace(operation) ||
            !AllOperations.Contains(operation, StringComparer.Ordinal))
        {
            error = $"Unknown operation '{operation}'. Expected one of: {string.Join(", ", AllOperations)}.";
            return false;
        }

        var kind = current.Kind;
        PackageVersion? result = (kind, operation, current.Beta) switch
        {
            (VersionKind.Release, "patch-prerelease", _) =>
                new PackageVersion(current.Major, current.Minor, current.Patch + 1, 1),
            (VersionKind.Release, "patch", _) =>
                new PackageVersion(current.Major, current.Minor, current.Patch + 1, Beta: null),
            (VersionKind.Release, "minor-prerelease", _) =>
                new PackageVersion(current.Major, current.Minor + 1, 0, 1),
            (VersionKind.Release, "major-prerelease", _) =>
                new PackageVersion(current.Major + 1, 0, 0, 1),

            (VersionKind.PatchPrerelease, "beta", { } beta) =>
                new PackageVersion(current.Major, current.Minor, current.Patch, beta + 1),
            (VersionKind.PatchPrerelease, "minor", _) =>
                new PackageVersion(current.Major, current.Minor + 1, 0, 1),
            (VersionKind.PatchPrerelease, "major", _) =>
                new PackageVersion(current.Major + 1, 0, 0, 1),
            (VersionKind.PatchPrerelease, "release", _) =>
                new PackageVersion(current.Major, current.Minor, current.Patch, Beta: null),

            (VersionKind.MinorPrerelease, "beta", { } beta) =>
                new PackageVersion(current.Major, current.Minor, 0, beta + 1),
            (VersionKind.MinorPrerelease, "major", _) =>
                new PackageVersion(current.Major + 1, 0, 0, 1),
            (VersionKind.MinorPrerelease, "release", _) =>
                new PackageVersion(current.Major, current.Minor, 0, Beta: null),

            (VersionKind.MajorPrerelease, "beta", { } beta) =>
                new PackageVersion(current.Major, 0, 0, beta + 1),
            (VersionKind.MajorPrerelease, "release", _) =>
                new PackageVersion(current.Major, 0, 0, Beta: null),

            _ => null,
        };

        if (result is not { } applied)
        {
            error =
                $"Operation '{operation}' is not allowed when the current version is {current} ({kind}).";
            return false;
        }

        next = applied;
        return true;
    }

    private static async Task<long?> GetLatestRunIdAsync()
    {
        var (exitCode, stdout) = await RunGhCaptureAsync(
            ["run", "list", "--workflow", WorkflowFile, "--limit", "1", "--json", "databaseId"])
            .ConfigureAwait(false);

        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(stdout);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
        {
            return null;
        }

        return doc.RootElement[0].TryGetProperty("databaseId", out var idProp) && idProp.TryGetInt64(out var id)
            ? id
            : null;
    }

    private static async Task<long?> WaitForNewRunIdAsync(long? previousRunId)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(60);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var latestId = await GetLatestRunIdAsync().ConfigureAwait(false);
            if (latestId is not null && latestId != previousRunId)
            {
                return latestId;
            }

            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }

        return null;
    }

    private static async Task<RunOutcome?> GetRunOutcomeAsync(long runId)
    {
        var (exitCode, stdout) = await RunGhCaptureAsync(
            [
                "run",
                "view",
                runId.ToString(CultureInfo.InvariantCulture),
                "--json",
                "status,conclusion,url,displayTitle",
            ]).ConfigureAwait(false);

        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        return new RunOutcome(
            root.TryGetProperty("displayTitle", out var title) ? title.GetString() ?? string.Empty : string.Empty,
            root.TryGetProperty("status", out var status) ? status.GetString() ?? string.Empty : string.Empty,
            root.TryGetProperty("conclusion", out var conclusion)
                ? conclusion.GetString() ?? string.Empty
                : string.Empty,
            root.TryGetProperty("url", out var url) ? url.GetString() ?? string.Empty : string.Empty);
    }

    private static async Task<bool> WaitForNuGetPackageAsync(string packageVersion)
    {
        // nuget.org validation/indexing usually finishes within ~15 minutes.
        var deadline = DateTimeOffset.UtcNow.AddMinutes(20);
        var pollInterval = TimeSpan.FromSeconds(15);
        var packageIdLower = ToNuGetFlatContainerToken(PackageId);
        var versionLower = ToNuGetFlatContainerToken(packageVersion);
        var nuspecUrl = $"{NuGetFlatContainerBase}/{packageIdLower}/{versionLower}/{packageIdLower}.nuspec";

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        var attempt = 0;
        while (DateTimeOffset.UtcNow < deadline)
        {
            attempt++;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, new Uri(nuspecUrl));
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead)
                    .ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.OK)
                {
                    Console.WriteLine($"Indexed after {attempt} check(s).");
                    return true;
                }

                Console.WriteLine(
                    $"Not available yet (HTTP {(int)response.StatusCode}); retrying in {pollInterval.TotalSeconds:0}s...");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                Console.WriteLine($"NuGet check failed ({ex.Message}); retrying in {pollInterval.TotalSeconds:0}s...");
            }

            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining < pollInterval ? remaining : pollInterval).ConfigureAwait(false);
        }

        return false;
    }

    private static string ToNuGetFlatContainerToken(string value) =>
        string.Create(value.Length, value, static (span, s) =>
        {
            for (var i = 0; i < s.Length; i++)
            {
                span[i] = char.ToLowerInvariant(s[i]);
            }
        });

    private static async Task<int> RunGhStreamingAsync(string[] arguments)
    {
        using var process = CreateProcess("gh", arguments, redirectOutput: false);
        process.Start();
        await process.WaitForExitAsync().ConfigureAwait(false);
        return process.ExitCode;
    }

    private static async Task<(int ExitCode, string StdOut)> RunGhCaptureAsync(string[] arguments) =>
        await RunCaptureAsync("gh", arguments).ConfigureAwait(false);

    private static async Task<(int ExitCode, string StdOut)> RunGitCaptureAsync(string[] arguments) =>
        await RunCaptureAsync("git", arguments).ConfigureAwait(false);

    private static async Task<(int ExitCode, string StdOut)> RunCaptureAsync(string fileName, string[] arguments)
    {
        using var process = CreateProcess(fileName, arguments, redirectOutput: true);
        process.Start();
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        _ = await stderrTask.ConfigureAwait(false);
        return (process.ExitCode, stdout);
    }

    private static Process CreateProcess(string fileName, string[] arguments, bool redirectOutput)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = redirectOutput,
            RedirectStandardError = redirectOutput,
        };

        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        return new Process { StartInfo = startInfo };
    }

    private enum VersionKind
    {
        Release,
        PatchPrerelease,
        MinorPrerelease,
        MajorPrerelease,
    }

    private readonly record struct PackageVersion(int Major, int Minor, int Patch, int? Beta)
        : IComparable<PackageVersion>
    {
        public static PackageVersion Zero { get; } = new(0, 0, 0, Beta: null);

        public VersionKind Kind
        {
            get
            {
                if (Beta is null)
                {
                    return VersionKind.Release;
                }

                if (Minor == 0 && Patch == 0)
                {
                    return VersionKind.MajorPrerelease;
                }

                if (Patch == 0)
                {
                    return VersionKind.MinorPrerelease;
                }

                return VersionKind.PatchPrerelease;
            }
        }

        public static bool TryParse(string text, out PackageVersion version)
        {
            version = default;
            var match = VersionRegex().Match(text.Trim());
            if (!match.Success)
            {
                return false;
            }

            var major = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var minor = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            var patch = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
            int? beta = null;
            if (match.Groups[4].Success)
            {
                beta = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
            }

            version = new PackageVersion(major, minor, patch, beta);
            return true;
        }

        public int CompareTo(PackageVersion other)
        {
            var core = Major.CompareTo(other.Major);
            if (core != 0)
            {
                return core;
            }

            core = Minor.CompareTo(other.Minor);
            if (core != 0)
            {
                return core;
            }

            core = Patch.CompareTo(other.Patch);
            if (core != 0)
            {
                return core;
            }

            // 1.0.0 > 1.0.0-betaNN
            if (Beta is null && other.Beta is null)
            {
                return 0;
            }

            if (Beta is null)
            {
                return 1;
            }

            if (other.Beta is null)
            {
                return -1;
            }

            return Beta.Value.CompareTo(other.Beta.Value);
        }

        public override string ToString()
        {
            var core = string.Create(
                CultureInfo.InvariantCulture,
                $"{Major}.{Minor}.{Patch}");
            if (Beta is null)
            {
                return core;
            }

            var betaText = Beta.Value < 100
                ? Beta.Value.ToString("D2", CultureInfo.InvariantCulture)
                : Beta.Value.ToString(CultureInfo.InvariantCulture);
            return string.Create(CultureInfo.InvariantCulture, $"{core}-beta{betaText}");
        }
    }

    [GeneratedRegex(@"^(\d+)\.(\d+)\.(\d+)(?:-beta(\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionRegex();

    private sealed record OperationChoice(string Operation, PackageVersion NextVersion);

    private sealed record RunOutcome(string DisplayTitle, string Status, string Conclusion, string Url);
}
