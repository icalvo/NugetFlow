using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Ic.NugetFlow;
using Spectre.Console;

Dictionary<string, string> flagOverrides;
string? configPath;
string[] remainder;
try
{
    (flagOverrides, configPath, remainder) = NugetFlowOptionsLoader.ParseCliFlags(args);
}
catch (InvalidOperationException ex)
{
    await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
    return 1;
}

if (remainder.Length >= 1 && remainder[0] is "-h" or "--help")
{
    PrintHelp();
    return 0;
}

NugetFlowOptions options;
try
{
    options = NugetFlowOptionsLoader.Load(configPath, flagOverrides);
}
catch (Exception ex) when (ex is InvalidOperationException or JsonException or IOException)
{
    await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
    return 1;
}

if (remainder.Length == 0)
{
    return await RunInteractiveAsync(options).ConfigureAwait(false);
}

var verb = remainder[0].Trim();
var verbArgs = remainder.AsSpan(1).ToArray();

return verb switch
{
    "next-version" => await RunNextVersionAsync(options, verbArgs).ConfigureAwait(false),
    "cut-changelog" => RunCutChangelog(options, verbArgs),
    "set-csproj-version" => RunSetCsprojVersion(options, verbArgs),
    _ => UnknownVerb(verb),
};

static int UnknownVerb(string verb)
{
    Console.Error.WriteLine($"Unknown verb '{verb}'. See --help.");
    return 1;
}

static async Task<int> RunNextVersionAsync(NugetFlowOptions options, string[] args)
{
    if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]))
    {
        await Console.Error.WriteLineAsync("Usage: next-version <operation>").ConfigureAwait(false);
        return 1;
    }

    PackageVersion current;
    try
    {
        current = await ResolveCurrentAsync(options).ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException)
    {
        await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
        return 1;
    }

    if (!VersionCalculator.TryApplyOperation(options, current, args[0].Trim(), out var next, out var error))
    {
        await Console.Error.WriteLineAsync(error).ConfigureAwait(false);
        return 1;
    }

    Console.WriteLine(options.FormatVersion(next));
    return 0;
}

static int RunCutChangelog(NugetFlowOptions options, string[] args)
{
    if (args.Length is < 1 or > 2 || string.IsNullOrWhiteSpace(args[0]))
    {
        Console.Error.WriteLine("Usage: cut-changelog <version> [output-file]");
        return 1;
    }

    var version = args[0].Trim();
    var outputPath = args.Length == 2 && !string.IsNullOrWhiteSpace(args[1])
        ? args[1].Trim()
        : null;

    try
    {
        ChangelogService.Cut(options, version, outputPath);
    }
    catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }

    if (outputPath is null)
    {
        Console.WriteLine($"Updated CHANGELOG for {version}.");
    }
    else
    {
        Console.WriteLine($"Wrote CHANGELOG for {version} to {outputPath}.");
    }

    return 0;
}

static int RunSetCsprojVersion(NugetFlowOptions options, string[] args)
{
    if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]))
    {
        Console.Error.WriteLine("Usage: set-csproj-version <version>");
        return 1;
    }

    var version = args[0].Trim();
    try
    {
        CsprojVersionUpdater.SetVersion(options, version);
    }
    catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }

    Console.WriteLine($"Set {options.CsprojPath} <Version> to {version}.");
    return 0;
}

static async Task<int> RunInteractiveAsync(NugetFlowOptions options)
{
    PackageVersion current;
    try
    {
        current = await ResolveCurrentAsync(options).ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException)
    {
        await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
        return 1;
    }

    AnsiConsole.MarkupLine($"Current latest: [bold]{options.FormatVersion(current)}[/]");

    bool unreleasedHasBullets;
    try
    {
        unreleasedHasBullets = ChangelogService.UnreleasedHasBullets(options);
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

    var releaseOp = SemVerOperations.Release;
    var choices = new List<OperationChoice>();
    foreach (var operation in SemVerOperations.All)
    {
        if (unreleasedHasBullets)
        {
            if (operation.Equals(releaseOp, StringComparison.Ordinal))
            {
                continue;
            }
        }
        else if (!operation.Equals(releaseOp, StringComparison.Ordinal))
        {
            continue;
        }

        if (VersionCalculator.TryApplyOperation(options, current, operation, out var next, out _))
        {
            choices.Add(new OperationChoice(operation, next));
        }
    }

    if (choices.Count == 0)
    {
        if (!unreleasedHasBullets)
        {
            await Console.Error.WriteLineAsync(
                $"No publish operations available: CHANGELOG Unreleased section is empty (only '{releaseOp}' is allowed), " +
                $"but '{releaseOp}' is not valid for current version {options.FormatVersion(current)}. " +
                "Add changelog bullets under Unreleased, then publish a prerelease or other non-release operation.")
                .ConfigureAwait(false);
        }
        else
        {
            await Console.Error.WriteLineAsync(
                $"No publish operations available for current version {options.FormatVersion(current)} with a non-empty Unreleased section.")
                .ConfigureAwait(false);
        }

        return 1;
    }

    var selected = AnsiConsole.Prompt(
        new SelectionPrompt<OperationChoice>()
            .Title("Select publish operation:")
            .UseConverter(c => $"{c.Operation} → {options.FormatVersion(c.NextVersion)}")
            .AddChoices(choices));

    var version = options.FormatVersion(selected.NextVersion);
    AnsiConsole.MarkupLine($"Publishing [bold]{version}[/] via [bold]{selected.Operation}[/]...");

    var previousRunId = await GetLatestRunIdAsync(options).ConfigureAwait(false);
    var triggerExit = await ProcessRunner.RunStreamingAsync(
        "gh",
        ["workflow", "run", options.WorkflowFile, "-f", $"operation={selected.Operation}"])
        .ConfigureAwait(false);
    if (triggerExit != 0)
    {
        await Console.Error.WriteLineAsync("Failed to trigger workflow.").ConfigureAwait(false);
        return triggerExit;
    }

    Console.WriteLine("Waiting for workflow run to start...");
    var runId = await WaitForNewRunIdAsync(options, previousRunId).ConfigureAwait(false);
    if (runId is null)
    {
        await Console.Error.WriteLineAsync("Timed out waiting for the workflow run to appear.")
            .ConfigureAwait(false);
        return 1;
    }

    Console.WriteLine($"Watching run {runId}...");
    _ = await ProcessRunner.RunStreamingAsync(
        "gh",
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
    Console.WriteLine($"Waiting for {options.PackageId} {version} to be indexed on nuget.org...");
    using var http = CreateHttpClient();
    if (!await NuGetVersionClient.WaitUntilAvailableAsync(
            options,
            version,
            http,
            timeout: TimeSpan.FromMinutes(20),
            pollInterval: TimeSpan.FromSeconds(30),
            log: Console.WriteLine).ConfigureAwait(false))
    {
        await Console.Error.WriteLineAsync(
            $"Timed out waiting for {options.PackageId} {version} to become available on nuget.org.")
            .ConfigureAwait(false);
        return 1;
    }

    Console.WriteLine($"Package is available: https://www.nuget.org/packages/{options.PackageId}/{version}");
    return 0;
}

static async Task<PackageVersion> ResolveCurrentAsync(NugetFlowOptions options)
{
    using var http = CreateHttpClient();
    return await VersionCalculator.ResolveCurrentVersionAsync(options, http).ConfigureAwait(false);
}

static HttpClient CreateHttpClient() =>
    new() { Timeout = TimeSpan.FromSeconds(30) };

static async Task<long?> GetLatestRunIdAsync(NugetFlowOptions options)
{
    var (exitCode, stdout) = await ProcessRunner.RunCaptureAsync(
        "gh",
        ["run", "list", "--workflow", options.WorkflowFile, "--limit", "1", "--json", "databaseId"])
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

static async Task<long?> WaitForNewRunIdAsync(NugetFlowOptions options, long? previousRunId)
{
    var deadline = DateTimeOffset.UtcNow.AddSeconds(60);
    while (DateTimeOffset.UtcNow < deadline)
    {
        var latestId = await GetLatestRunIdAsync(options).ConfigureAwait(false);
        if (latestId is not null && latestId != previousRunId)
        {
            return latestId;
        }

        await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
    }

    return null;
}

static async Task<RunOutcome?> GetRunOutcomeAsync(long runId)
{
    var (exitCode, stdout) = await ProcessRunner.RunCaptureAsync(
        "gh",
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

static void PrintHelp()
{
    Console.WriteLine(
        """
        Install (global tool):
          dotnet tool install -g Ic.NugetFlow

        Usage:
          nugetflow [--config path] [--package-id id] […] 
              Interactive: show latest version, pick an operation, trigger workflow, wait for NuGet.
          nugetflow […] next-version <operation>
              Print the next version for <operation>.
          nugetflow […] cut-changelog <version> [output-file]
              Cut CHANGELOG Unreleased (or consolidate prereleases).
          nugetflow […] set-csproj-version <version>
              Set the configured csproj <Version> element.
          nugetflow -h|--help

        Options are loaded from .nugetflow.json in the working directory (or --config),
        then overridden by flags such as --package-id, --csproj-path, --changelog-path,
        --prerelease-label, --workflow-file, --changelog-compare-link-prefix,
        --changelog-tag-link-prefix, --git-tag-prefix.

        Also: dotnet run --project src/CommandLine -- […]

        Operations (state-dependent; invalid ones fail):
          patch-prerelease, patch, minor-prerelease, major-prerelease,
          prerelease, minor, major, release

        Interactive also filters by CHANGELOG Unreleased:
          non-empty → release hidden; empty → only release shown.

        Current version is SemVer max(NuGet latest, highest tagged version), or 0.0.0 if none.
        """);
}

sealed record OperationChoice(string Operation, PackageVersion NextVersion);

sealed record RunOutcome(string DisplayTitle, string Status, string Conclusion, string Url);
