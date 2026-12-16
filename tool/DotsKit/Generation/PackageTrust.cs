using System.Security.Cryptography;

namespace DotsKit.Generation;

internal interface IPackageTrust
{
    Task<string> VerifiedAsync(string packageId, string version, string folder, CancellationToken ct);

    Task<string> VerifiedLocalAsync(string path, string version, CancellationToken ct);
}

/// <summary>
/// ADR-011, section 2: one hash per version, and it is the same everywhere - what the tool states, what nuget.org serves,
/// what GitHub Packages holds and what GitHub Releases carries. The tool checks its own pair of that invariant: the
/// package it downloads must hash to what it trusts for the version. The other channels are checked by the release
/// pipeline, which publishes one file to all of them and one <c>.sha256</c> beside it.
///
/// The hash the tool trusts comes from the release page, and for a release that predates the page's hashes - everything
/// before 3.0 - from <see cref="LegacyPackageHashes"/>. A version with neither has no way in.
/// </summary>
internal sealed class PackageTrust(HttpClient http) : IPackageTrust
{
    /// <summary>Where the release's packages and their hashes live.</summary>
    private static readonly Uri Releases = new("https://github.com/sawking-tech/DotNetSolutionKit/releases/download/");

    /// <summary>
    /// The package to install: the version's nupkg from nuget.org, checked against the hash trusted for it, saved in
    /// <paramref name="folder"/>.
    /// </summary>
    /// <param name="packageId">The template's package at nuget.org.</param>
    /// <param name="version">The release about to be installed.</param>
    /// <param name="folder">Where the checked package is written.</param>
    /// <param name="ct">Cancels the calls.</param>
    public async Task<string> VerifiedAsync(string packageId, string version, string folder, CancellationToken ct)
    {
        var name = $"{packageId}.{version}.nupkg";
        #region DANGER ZONE - ADR-011, section 2: the only way a published package enters a solution. A change here needs its reason in the pull request.
        // Every install of a published version passes here, and the answer it gives is never "take it anyway". The hash
        // the tool trusts comes from the release page, or from the frozen table for what predates it; a version with
        // neither has no way in, and a mismatch stops the run. Widening this - taking a package without a hash, skipping
        // the comparison, falling back on a failure - is exactly the hole ADR-011 names, and it would open quietly.
        if ((await ReleaseHashAsync(name, version, ct) ?? LegacyPackageHashes.Of(version)) is not { } expected)
        {
            throw new InvalidOperationException(
                $"{name} has no SHA-256 to check against: not on its release page, and not in the table this tool carries for releases before 3.0. "
                + $"An unverifiable package is not installed (ADR-011, section 2); name a release of the template, or report this to {Repository.Url}/issues.");
        }

        var path = await DownloadAsync(packageId, version, folder, name, ct);
        var actual = await HashOfAsync(path, ct);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(path);
            throw new InvalidOperationException(
                $"{name} from nuget.org hashes to {actual}, and the tool trusts {expected} for the version: the channels disagree, so one of them was modified and which one cannot be told from the two. "
                + $"dotskit does not install it, and no command of this tool will (ADR-011, section 2). {Report}");
        }

        return path;
        #endregion
    }

    /// <summary>
    /// What a person does with a disagreement: the issue tracker, and the three facts that make the report actionable
    /// without a round of questions.
    /// </summary>
    private static string Report =>
        $"Please open an issue at {Repository.Url}/issues and say: the version, the two hashes above, and the channel the package came from. "
        + "Do not install this version by hand until the project answers - a disagreement is the signal the check exists for.";

    /// <summary>
    /// A package from a local folder, held to the same invariant: its hash, computed from the file, must be the hash the
    /// tool trusts for the version. A package built on the machine is not a published release for the cooldown, but the
    /// folder cannot carry bytes the release does not name.
    /// </summary>
    /// <param name="path">The nupkg in the folder the variable names.</param>
    /// <param name="version">The release the package claims to be.</param>
    /// <param name="ct">Cancels the calls.</param>
    public async Task<string> VerifiedLocalAsync(string path, string version, CancellationToken ct)
    {
        var name = Path.GetFileName(path);
        if ((await ReleaseHashAsync(name, version, ct) ?? LegacyPackageHashes.Of(version)) is not { } expected)
        {
            throw new InvalidOperationException(
                $"{name} is in {TemplatePackages.PackagesVariable}, and the tool has no hash to check it against: not on its release page, and not in the table for releases before 3.0. "
                + $"An unverifiable package is not installed (ADR-011, section 2); name a release of the template, or report this to {Repository.Url}/issues.");
        }

        var actual = await HashOfAsync(path, ct);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{name} in {TemplatePackages.PackagesVariable} hashes to {actual}, and the tool trusts {expected} for {version}. "
                + $"The folder does not vouch for a package (ADR-011, section 2); dotnet pack it from the tagged sources, or unset {TemplatePackages.PackagesVariable}. {Report}");
        }

        return path;
    }

    /// <summary>The nupkg of a published version, written into <paramref name="folder"/>.</summary>
    private async Task<string> DownloadAsync(string packageId, string version, string folder, string name, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        await using var download = await http.GetStreamAsync(PackageUrl(packageId, version), ct);
        await using var file = File.Create(path);
        await download.CopyToAsync(file, ct);
        return path;
    }

    private static Uri PackageUrl(string packageId, string version)
    {
        var id = packageId.ToLowerInvariant();
        return new Uri($"https://api.nuget.org/v3-flatcontainer/{id}/{version.ToLowerInvariant()}/{id}.{version.ToLowerInvariant()}.nupkg");
    }

    /// <summary>The SHA-256 the release carries for a package, or null when the release carries none.</summary>
    private async Task<string?> ReleaseHashAsync(string name, string version, CancellationToken ct)
    {
        try
        {
            var text = await http.GetStringAsync(new Uri(Releases, $"v{version}/{name}.sha256"), ct);
            // sha256sum writes "<hash> *<name>"; a bare hash is taken as it is.
            var hash = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return hash is { Length: 64 } && hash.All(Uri.IsHexDigit) ? hash : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static async Task<string> HashOfAsync(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, ct)).ToLowerInvariant();
    }
}
