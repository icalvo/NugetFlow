using System.Text.Json.Serialization;

namespace Ic.NugetFlow;

/// <summary>
/// JSON shape for <c>.nugetflow.json</c>. All properties optional so CLI flags can fill gaps.
/// </summary>
public sealed class NugetFlowConfigDocument
{
    [JsonPropertyName("packageId")]
    public string? PackageId { get; init; }

    [JsonPropertyName("changelogPath")]
    public string? ChangelogPath { get; init; }

    [JsonPropertyName("csprojPath")]
    public string? CsprojPath { get; init; }

    [JsonPropertyName("prereleaseLabel")]
    public string? PrereleaseLabel { get; init; }

    [JsonPropertyName("prereleaseNumberMinDigits")]
    public int? PrereleaseNumberMinDigits { get; init; }

    [JsonPropertyName("nuGetFlatContainerBase")]
    public string? NuGetFlatContainerBase { get; init; }

    [JsonPropertyName("workflowFile")]
    public string? WorkflowFile { get; init; }

    [JsonPropertyName("changelogCompareLinkPrefix")]
    public string? ChangelogCompareLinkPrefix { get; init; }

    [JsonPropertyName("changelogTagLinkPrefix")]
    public string? ChangelogTagLinkPrefix { get; init; }

    [JsonPropertyName("unreleasedSectionHeading")]
    public string? UnreleasedSectionHeading { get; init; }

    [JsonPropertyName("unreleasedLabel")]
    public string? UnreleasedLabel { get; init; }

    [JsonPropertyName("changelogCategories")]
    public IReadOnlyList<string>? ChangelogCategories { get; init; }

    [JsonPropertyName("gitTagPrefix")]
    public string? GitTagPrefix { get; init; }

    [JsonPropertyName("operations")]
    public SemVerOperationNamesDocument? Operations { get; init; }
}
