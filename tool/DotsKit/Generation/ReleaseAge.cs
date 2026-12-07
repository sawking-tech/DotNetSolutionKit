using System.Text.Json;

namespace DotsKit.Generation;

/// <summary>
/// ADR-011, section 3: a release is not taken young. The tool reads the publication date of the version it is about
/// to install and refuses a release younger than a cooldown - 48 hours by default - because the report of a malicious
/// release comes after it is out, and the window is the time the project and the community have to notice. A local
/// feed named by <c>DOTSKIT_TEMPLATE_PACKAGES</c> is exempt: a package on the machine is not a published release.
/// </summary>
internal sealed class ReleaseAge(HttpClient http)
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
        if (hours <= 0 || TemplatePackages.Folder is not null || !TemplateVersions.IsPublished(version))
        {
            return null;
        }

        var published = await PublishedAtAsync(packageId, version, ct);
        if (published is not { } at)
        {
            return null;
        }

        var age = DateTimeOffset.UtcNow - at;
        if (age >= TimeSpan.FromHours(hours))
        {
            return null;
        }

        var left = TimeSpan.FromHours(hours) - age;
        var wait = $"{version} was published {age.TotalHours:0.#} hour(s) ago; this solution takes a release once it is {hours} hour(s) old, in {left.TotalHours:0.#} hour(s).";
        return fromManifest
            ? wait
            : wait + " The cooldown is the window in which a compromised or withdrawn release is caught before it reaches your solution (ADR-011). "
                + "To take it now anyway, run the command again with --cooldown 0; with no one at the terminal, pass --cooldown 0 --yes so the skip is recorded in the run's own answer.";
    }

    /// <summary>The publication time nuget.org reports for a version, or null when it reports none.</summary>
    private async Task<DateTimeOffset?> PublishedAtAsync(string packageId, string version, CancellationToken ct)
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
            return document.RootElement.TryGetProperty("published", out var published)
                && DateTimeOffset.TryParse(published.GetString(), out var at) ? at : null;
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
}
