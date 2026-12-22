using System.Text.RegularExpressions;

return SetCsprojVersionApp.Run(args);

internal static partial class SetCsprojVersionApp
{
    private const string CsprojPath = "src/NugetFlow.csproj";

    public static int Run(string[] args)
    {
        if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]) || args[0] is "-h" or "--help")
        {
            Console.Error.WriteLine("Usage: dotnet run --file SetCsprojVersion.cs -- <version>");
            return args.Length == 1 && args[0] is "-h" or "--help" ? 0 : 1;
        }

        var version = args[0].Trim();
        if (!VersionRegex().IsMatch(version))
        {
            Console.Error.WriteLine(
                $"Version '{version}' does not match X.Y.Z or X.Y.Z-betaNN.");
            return 1;
        }

        try
        {
            UpdateCsprojVersion(version);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        Console.WriteLine($"Set {CsprojPath} <Version> to {version}.");
        return 0;
    }

    private static void UpdateCsprojVersion(string version)
    {
        if (!File.Exists(CsprojPath))
        {
            throw new InvalidOperationException($"File not found: {CsprojPath}");
        }

        var text = File.ReadAllText(CsprojPath);
        if (!CsprojVersionRegex().IsMatch(text))
        {
            throw new InvalidOperationException(
                $"Could not find a <Version>...</Version> element in {CsprojPath}.");
        }

        var updated = CsprojVersionRegex().Replace(
            text,
            match => string.Concat(match.Groups[1].Value, version, match.Groups[2].Value),
            count: 1);

        File.WriteAllText(CsprojPath, updated);
    }

    [GeneratedRegex(@"^(\d+)\.(\d+)\.(\d+)(?:-beta(\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionRegex();

    [GeneratedRegex(@"(<Version>)[^<]+(</Version>)", RegexOptions.CultureInvariant)]
    private static partial Regex CsprojVersionRegex();
}
