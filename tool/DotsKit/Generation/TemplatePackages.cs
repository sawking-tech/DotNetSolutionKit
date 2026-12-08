namespace DotsKit.Generation;

/// <summary>
/// The opt-in local source of the template's package, for a package built on the machine but not published yet: a step of
/// working on the template itself, and a Debug build only. In a release build none of this code exists - the compiler cuts
/// it out - and every package comes from the channel that published it, so a released tool has one way in and no second.
/// Building from the sources is a different path (<c>DOTSKIT_TEMPLATE_SOURCE</c>) and is unaffected either way.
/// </summary>
internal static class TemplatePackages
{
    /// <summary>The environment variable naming the folder with the template's nupkg files: read only by a Debug build, named in every one.</summary>
    public const string PackagesVariable = "DOTSKIT_TEMPLATE_PACKAGES";

#if DEBUG
    /// <summary>The folder the variable names, or null when it names none.</summary>
    public static string? Folder => Environment.GetEnvironmentVariable(PackagesVariable) is { Length: > 0 } folder ? folder : null;

    /// <summary>The nupkg of <paramref name="packageId"/> of <paramref name="version"/> in <paramref name="folder"/>, when a folder is given.</summary>
    public static string? PackageIn(string? folder, string packageId, string version) =>
        folder is null ? null : Path.Combine(folder, $"{packageId}.{version}.nupkg");

    /// <summary>
    /// The package to install for a published version: the nupkg of the folder when the variable is set and the file
    /// is there, else null, and the caller takes it from nuget.org. While a version publishes to two ids (the 3.0
    /// bridge), the folder's file under <paramref name="bridgeId"/> serves as well. A set variable without the file is a
    /// mistake worth naming, not a silent fall back to the network.
    /// </summary>
    public static string? PackageInFolder(string? folder, string packageId, string version, string? bridgeId = null)
    {
        var package = PackageIn(folder, packageId, version);
        if (package is null)
        {
            return null;
        }

        if (File.Exists(package))
        {
            return package;
        }

        if (bridgeId is not null && PackageIn(folder, bridgeId, version) is { } bridge && File.Exists(bridge))
        {
            return bridge;
        }

        throw new InvalidOperationException(
            $"{packageId}.{version}.nupkg is not in {PackagesVariable} ({folder}): dotnet pack the template into the folder, or unset {PackagesVariable} to take the package from nuget.org.");
    }
#endif
}
