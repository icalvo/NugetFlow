using System.Text.Json.Serialization;

namespace Ic.NugetFlow;

/// <summary>
/// Optional override of SemVer operation names in config JSON.
/// </summary>
public sealed class SemVerOperationNamesDocument
{
    [JsonPropertyName("patchPrerelease")]
    public string? PatchPrerelease { get; init; }

    [JsonPropertyName("patch")]
    public string? Patch { get; init; }

    [JsonPropertyName("minorPrerelease")]
    public string? MinorPrerelease { get; init; }

    [JsonPropertyName("majorPrerelease")]
    public string? MajorPrerelease { get; init; }

    [JsonPropertyName("incrementPrerelease")]
    public string? IncrementPrerelease { get; init; }

    [JsonPropertyName("minor")]
    public string? Minor { get; init; }

    [JsonPropertyName("major")]
    public string? Major { get; init; }

    [JsonPropertyName("release")]
    public string? Release { get; init; }
}
