using System.Globalization;
using System.Text.Json;

namespace DotsKit.Io;

/// <summary>Parsed .NET SDK version (major.minor.patch with optional prerelease label).</summary>
internal readonly record struct SdkVersion(int Major, int Minor, int Patch, string? Prerelease = null) : IComparable<SdkVersion>
{
    public int FeatureBand => Patch / 100;

    public int CompareTo(SdkVersion other)
    {
        var cmp = Major.CompareTo(other.Major);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0)
        {
            return cmp;
        }

        // Stable releases sort higher than prereleases of the same numeric version.
        if (Prerelease is null && other.Prerelease is null)
        {
            return 0;
        }

        if (Prerelease is null)
        {
            return 1;
        }

        if (other.Prerelease is null)
        {
            return -1;
        }

        return StringComparer.OrdinalIgnoreCase.Compare(Prerelease, other.Prerelease);
    }

    public override string ToString() => Prerelease is null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{Prerelease}";

    public static bool TryParse(string? text, out SdkVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        var dash = trimmed.IndexOf('-');
        var core = dash >= 0 ? trimmed[..dash] : trimmed;
        var prerelease = dash >= 0 && dash + 1 < trimmed.Length ? trimmed[(dash + 1)..] : null;
        var parts = core.Split('.');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        version = new SdkVersion(major, minor, patch, prerelease);
        return true;
    }
}

/// <summary>
/// Preflight check ensuring an installed .NET SDK satisfies the target template's <c>global.json</c>
/// before any files are written to the solution.
/// </summary>
internal interface ISdkChecker
{
    Task EnsureSatisfiedAsync(string? templateRoot, bool noBuild, CancellationToken ct);
}

internal sealed class DotnetSdkChecker(IProcessRunner runner) : ISdkChecker
{
    public async Task EnsureSatisfiedAsync(string? templateRoot, bool noBuild, CancellationToken ct)
    {
        if (noBuild || string.IsNullOrEmpty(templateRoot))
        {
            return;
        }

        var globalJsonPath = Path.Combine(templateRoot, "global.json");
        if (!File.Exists(globalJsonPath))
        {
            return;
        }

        var requirement = ReadRequiredSdk(await File.ReadAllTextAsync(globalJsonPath, ct));
        if (requirement is null)
        {
            return;
        }

        var listed = await runner.RunAsync("dotnet", ["--list-sdks"], templateRoot, ct);
        if (listed.Code != 0)
        {
            return;
        }

        var installed = ParseInstalledSdks(listed.Output);
        if (IsSatisfied(requirement.Value.Version, requirement.Value.RollForward, installed))
        {
            return;
        }

        var found = installed.Count == 0
            ? "none"
            : string.Join(", ", installed.Select(v => v.ToString()));
        throw new InvalidOperationException(
            $"Target template requires .NET SDK {requirement.Value.Version} (rollForward: {requirement.Value.RollForward}), installed: {found}. "
            + $"{InstallHint(requirement.Value.Version)} Or pass --no-build to write files without building.");
    }

    internal static IReadOnlyList<SdkVersion> ParseInstalledSdks(string output)
    {
        var result = new List<SdkVersion>();
        foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var space = line.IndexOf(' ');
            var token = space > 0 ? line[..space] : line;
            if (SdkVersion.TryParse(token, out var version))
            {
                result.Add(version);
            }
        }

        return result;
    }

    internal static (SdkVersion Version, string RollForward)? ReadRequiredSdk(string globalJsonText)
    {
        try
        {
            using var doc = JsonDocument.Parse(globalJsonText, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            if (!doc.RootElement.TryGetProperty("sdk", out var sdk) || sdk.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!sdk.TryGetProperty("version", out var versionEl) || versionEl.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            if (!SdkVersion.TryParse(versionEl.GetString(), out var version))
            {
                return null;
            }

            var rollForward = sdk.TryGetProperty("rollForward", out var rfEl) && rfEl.ValueKind == JsonValueKind.String
                ? rfEl.GetString() ?? "latestPatch"
                : "latestPatch";

            return (version, rollForward);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static bool IsSatisfied(SdkVersion required, string rollForward, IReadOnlyList<SdkVersion> installed)
    {
        var policy = rollForward.Trim().ToLowerInvariant();
        foreach (var candidate in installed)
        {
            // Prerelease SDKs only satisfy prerelease requirements unless exact match.
            if (candidate.Prerelease is not null && required.Prerelease is null && policy != "disable")
            {
                continue;
            }

            var matches = policy switch
            {
                "disable" => candidate.CompareTo(required) == 0,
                "patch" or "latestpatch" => candidate.Major == required.Major
                    && candidate.Minor == required.Minor
                    && candidate.FeatureBand == required.FeatureBand
                    && candidate.CompareTo(required) >= 0,
                "feature" or "latestfeature" => candidate.Major == required.Major
                    && candidate.Minor == required.Minor
                    && candidate.CompareTo(required) >= 0,
                "minor" or "latestminor" => candidate.Major == required.Major
                    && candidate.CompareTo(required) >= 0,
                "major" or "latestmajor" => candidate.CompareTo(required) >= 0,
                _ => candidate.CompareTo(required) >= 0,
            };

            if (matches)
            {
                return true;
            }
        }

        return false;
    }

    internal static string InstallHint(SdkVersion required)
    {
        var url = $"https://dot.net/download/dotnet/{required.Major}.{required.Minor}";
        if (OperatingSystem.IsWindows())
        {
            return $"Install it with `winget install Microsoft.DotNet.SDK.{required.Major}` or download from {url}.";
        }

        if (OperatingSystem.IsMacOS())
        {
            return $"Install it with `brew install --cask dotnet-sdk` or download from {url}.";
        }

        return $"Install it via dotnet-install.sh (`--channel {required.Major}.{required.Minor}`) or download from {url}.";
    }
}
