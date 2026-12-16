using System.Text.Json;

namespace DotsKit.Generation;

internal interface IReleaseAge
{
    Task<string?> WhyTooYoungAsync(string packageId, string version, int hours, bool fromManifest, CancellationToken ct);
}

/// <summary>
/// ADR-011, section 3: a release is not taken young. The tool reads the publication date of the version it is about
/// to install and refuses a release younger than a cooldown - 48 hours by default - because the report of a malicious
/// release comes after it is out, and the window is the time the project and the community have to notice. A local
/// feed named by <c>DOTSKIT_TEMPLATE_PACKAGES</c> is exempt: a package on the machine is not a published release.
/// </summary>
internal sealed class ReleaseAge(HttpClient http) : IReleaseAge
{
    /// <summary>The manifest's field and the option's name that set the cooldown in hours.</summary>
    public const string CooldownHours = "cooldownHours";

    /// <summary>The tool's own cooldown: a solution may raise it, never lower it.</summary>
    public const int DefaultHours = 48;

    /// <summary>Why <paramref name="version"/> of <paramref name="packageId"/> cannot be taken yet, or null when it can.</summary>
    /// <param name="packageId">The template's package at nuget.org.</param>
    /// <param name="version">The release about to be installed.</param>
    /// <param name="hours">The cooldown in hours; 0 skips the wait.</param>
    /// <param name="fromManifest">The cooldown came from the solution's own manifest: the team set it, and no advice to skip is given.</param>
    /// <param name="ct">Cancels the call.</param>
    public async Task<string?> WhyTooYoungAsync(string packageId, string version, int hours, bool fromManifest, CancellationToken ct)
    {
        if (!TemplateVersions.IsPublished(version))
        {
            return null;
        }

#if DEBUG
        // A package built on the machine is not a published release: the cooldown has nothing to count for it.
        if (TemplatePackages.Folder is not null)
        {
            return null;
        }
#endif

        if (await FactOfAsync(packageId, version, ct) is not { } fact)
        {
            return null;
        }

        #region DANGER ZONE - ADR-011, sections 3 and 4: quarantine. Do not change without a reason in the pull request.
        // Two answers live here, and both stand between a solution and a release. The flag is absolute: whatever --cooldown
        // and --yes say, a release nuget.org marks as deprecated does not enter a solution. The age is the window in which
        // a release nobody has looked at yet is caught. A change in this region is expected to be near zero; loosing the
        // flag, or making the cooldown skippable without the command saying so, is the compromise ADR-011 names.
        if (fact.Deprecation is { } deprecation)
        {
            return $"{version} is deprecated on nuget.org: {deprecation}. A flagged release is not installed (ADR-011, section 4); "
                + "a version is not redeemed once flagged, and the recovery is the next release of the template.";
        }

        if (hours <= 0)
        {
            return null;
        }

        var age = DateTimeOffset.UtcNow - fact.Published;
        if (age >= TimeSpan.FromHours(hours))
        {
            return null;
        }
        #endregion

        var left = TimeSpan.FromHours(hours) - age;
        var wait = $"{version} was published {age.TotalHours:0.#} hour(s) ago; this solution takes a release once it is {hours} hour(s) old, in {left.TotalHours:0.#} hour(s).";
        return fromManifest
            ? wait
            : wait + " The cooldown is the window in which a compromised or withdrawn release is caught before it reaches your solution (ADR-011). "
                + "To take it now anyway, run the command again with --cooldown 0; with no one at the terminal, pass --cooldown 0 --yes so the skip is recorded in the run's own answer.";
    }

    /// <summary>What nuget.org states about a version: when it was published, and its flag when it carries one.</summary>
    /// <param name="Published">The publication time.</param>
    /// <param name="Deprecation">Why the version is deprecated, its own words; null when it is not.</param>
    public sealed record Fact(DateTimeOffset Published, string? Deprecation);

    /// <summary>What nuget.org states about a version, or null when it states nothing the tool can read.</summary>
    private async Task<Fact?> FactOfAsync(string packageId, string version, CancellationToken ct)
    {
        var id = packageId.ToLowerInvariant();
        var url = new Uri($"https://api.nuget.org/v3/registration5-gz-semver2/{id}/{version.ToLowerInvariant()}.json");
        try
        {
            using var response = await http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var body = await response.Content.ReadAsStreamAsync(ct);
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: ct);
            if (!document.RootElement.TryGetProperty("published", out var published)
                || !DateTimeOffset.TryParse(published.GetString(), out var at))
            {
                return null;
            }

            return new Fact(at, DeprecationOf(document.RootElement));
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (JsonException)
        {
            // A version nuget.org has nothing on answers with an XML error page, not JSON: it is no fact, not a failure
            // of the run. The cooldown and the flag are checks on what is known; what is unknown is not refused for it.
            return null;
        }
    }

    /// <summary>
    /// The deprecation a registration page carries: nuget.org puts it under catalogEntry, and its reason and message
    /// are the words a person reads. A version that is merely unlisted is not flagged - it is withdrawn from search,
    /// not said to be bad, and a solution already on it stays on it.
    /// </summary>
    private static string? DeprecationOf(JsonElement page)
    {
        if (!page.TryGetProperty("catalogEntry", out var entry)
            || !entry.TryGetProperty("deprecation", out var deprecation))
        {
            return null;
        }

        var reason = deprecation.TryGetProperty("reasons", out var reasons) && reasons.ValueKind == JsonValueKind.Array
            ? string.Join(", ", reasons.EnumerateArray().Select(r => r.GetString()).OfType<string>())
            : "";
        var message = deprecation.TryGetProperty("message", out var text) ? text.GetString() : null;
        var says = string.Join("; ", new[] { reason, message }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return says.Length == 0 ? "the package states no reason" : says;
    }
}
