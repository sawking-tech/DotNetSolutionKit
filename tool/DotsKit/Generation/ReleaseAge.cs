using System.IO.Compression;
using System.Text.Json;

namespace DotsKit.Generation;

internal interface IReleaseAge
{
    Task<string?> WhyTooYoungAsync(string packageId, string version, int hours, bool fromManifest, CancellationToken ct);
}

/// <summary>
/// ADR-011, sections 3 and 4: a release is not taken young, and a release flagged as deprecated on nuget.org or
/// named by a GitHub Security Advisory is refused whatever the flags say. Both lookups fail closed so a transient
/// outage or tampered response cannot silently bypass quarantine. A local feed named by
/// <c>DOTSKIT_TEMPLATE_PACKAGES</c> is exempt in DEBUG builds: a package on the machine is not a published release.
/// </summary>
internal sealed class ReleaseAge(HttpClient http, TimeProvider? timeProvider = null) : IReleaseAge
{
    /// <summary>The manifest's field and the option's name that set the cooldown in hours.</summary>
    public const string CooldownHours = "cooldownHours";

    /// <summary>The tool's own cooldown: a solution may raise it, never lower it.</summary>
    public const int DefaultHours = 48;

    private static readonly Uri AdvisoriesUrl = new("https://api.github.com/repos/sawking-tech/DotNetSolutionKit/security-advisories?per_page=100");

    private const int MaxAdvisoryPages = 20;

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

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

        #region DANGER ZONE - ADR-011, sections 3 and 4: quarantine. Do not change without a reason in the pull request.
        // Three checks stand between a solution and a release: nuget.org deprecation, GitHub Security Advisories,
        // and the cooldown window. Deprecation and advisories are absolute: whatever --cooldown and --yes say, a
        // flagged release does not enter a solution. Lookup errors fail closed so quarantine cannot be bypassed
        // silently by a network failure or malformed response.
        var lookup = await FactOfAsync(packageId, version, ct);
        if (lookup.Failure is { } nugetFailure)
        {
            return $"Could not verify {version} of {packageId} on nuget.org ({nugetFailure}). "
                + "An unverified release is not installed (ADR-011, sections 3 and 4); check network access and try again.";
        }

        var fact = lookup.Fact!;
        if (fact.Deprecation is { } deprecation)
        {
            return $"{version} is deprecated on nuget.org: {deprecation}. A flagged release is not installed (ADR-011, section 4); "
                + "a version is not redeemed once flagged, and the recovery is the next release of the template.";
        }

        var advisoryLookup = await AdvisoryOfAsync(packageId, version, ct);
        if (advisoryLookup.Failure is { } ghsaFailure)
        {
            return $"Could not verify GitHub Security Advisories for {version} of {packageId} ({ghsaFailure}). "
                + "An unverified release is not installed (ADR-011, section 4); check network access and try again.";
        }

        if (advisoryLookup.Advisory is { } advisory)
        {
            return $"{version} is named by GitHub Security Advisory {advisory}. A flagged release is not installed (ADR-011, section 4); "
                + "a version is not redeemed once flagged, and the recovery is the next release of the template.";
        }

        if (hours <= 0)
        {
            return null;
        }

        var age = clock.GetUtcNow() - fact.Published;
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

    private sealed record NuGetLookup(Fact? Fact, string? Failure);

    private sealed record AdvisoryLookup(string? Advisory, string? Failure);

    /// <summary>What nuget.org states about a version, failing closed when the endpoint cannot be read.</summary>
    private async Task<NuGetLookup> FactOfAsync(string packageId, string version, CancellationToken ct)
    {
        var id = packageId.ToLowerInvariant();
        var url = new Uri($"https://api.nuget.org/v3/registration5-gz-semver2/{id}/{version.ToLowerInvariant()}.json");
        try
        {
            using var response = await http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                return new NuGetLookup(null, $"HTTP {(int)response.StatusCode}");
            }

            await using var body = await ReadBodyStreamAsync(response, ct);
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: ct);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new NuGetLookup(null, "expected JSON object from nuget.org");
            }

            if (!TryGetString(document.RootElement, "published", out var published)
                || !DateTimeOffset.TryParse(published, out var at))
            {
                return new NuGetLookup(null, "missing or invalid published timestamp");
            }

            var deprecation = await DeprecationOfAsync(document.RootElement, ct);
            if (deprecation.Failure is { } depFailure)
            {
                return new NuGetLookup(null, depFailure);
            }

            return new NuGetLookup(new Fact(at, deprecation.Message), null);
        }
        catch (HttpRequestException ex)
        {
            return new NuGetLookup(null, ex.Message);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new NuGetLookup(null, "request timed out");
        }
        catch (JsonException)
        {
            return new NuGetLookup(null, "invalid JSON response");
        }
        catch (InvalidDataException)
        {
            return new NuGetLookup(null, "invalid compressed response");
        }
    }

    /// <summary>
    /// Checks published GitHub Security Advisories for this repository against <paramref name="packageId"/> (and its
    /// bridge id on 3.x) and <paramref name="version"/>. Fails closed on network, HTTP, or JSON errors.
    /// </summary>
    private async Task<AdvisoryLookup> AdvisoryOfAsync(string packageId, string version, CancellationToken ct)
    {
        try
        {
            var bridgeId = TemplateVersions.BridgeIdOf(version);
            Uri? nextUrl = AdvisoriesUrl;
            for (var page = 0; nextUrl is not null && page < MaxAdvisoryPages; page++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, nextUrl);
                request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                request.Headers.TryAddWithoutValidation("User-Agent", "dotskit");
                request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");

                using var response = await http.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                {
                    return new AdvisoryLookup(null, $"HTTP {(int)response.StatusCode}");
                }

                await using var body = await ReadBodyStreamAsync(response, ct);
                using var document = await JsonDocument.ParseAsync(body, cancellationToken: ct);
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                {
                    return new AdvisoryLookup(null, "expected JSON array of advisories");
                }

                if (FindMatchingAdvisory(document.RootElement, packageId, bridgeId, version) is { } match)
                {
                    return new AdvisoryLookup(match, null);
                }

                nextUrl = NextPageUrl(response);
            }

            return new AdvisoryLookup(null, null);
        }
        catch (HttpRequestException ex)
        {
            return new AdvisoryLookup(null, ex.Message);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new AdvisoryLookup(null, "request timed out");
        }
        catch (JsonException)
        {
            return new AdvisoryLookup(null, "invalid JSON response");
        }
        catch (InvalidDataException)
        {
            return new AdvisoryLookup(null, "invalid compressed response");
        }
    }

    private static string? FindMatchingAdvisory(JsonElement advisories, string packageId, string? bridgeId, string version)
    {
        foreach (var entry in advisories.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (TryGetString(entry, "state", out var state)
                && !string.Equals(state, "published", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!entry.TryGetProperty("vulnerabilities", out var vulnerabilities)
                || vulnerabilities.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var vulnerability in vulnerabilities.EnumerateArray())
            {
                if (vulnerability.ValueKind != JsonValueKind.Object || !MatchesPackage(vulnerability, packageId, bridgeId))
                {
                    continue;
                }

                var range = TryGetString(vulnerability, "vulnerable_version_range", out var rangeText) ? rangeText : null;
                if (!MatchesVersionRange(version, range))
                {
                    continue;
                }

                var ghsaId = TryGetString(entry, "ghsa_id", out var idText) ? idText : null;
                var summary = TryGetString(entry, "summary", out var sumText) ? sumText : null;
                var label = string.Join(": ", new[] { ghsaId, summary }.Where(s => !string.IsNullOrWhiteSpace(s)));
                return label.Length == 0 ? "unknown advisory" : label;
            }
        }

        return null;
    }

    private static Uri? NextPageUrl(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Link", out var values))
        {
            return null;
        }

        foreach (var header in values)
        {
            foreach (var part in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!part.Contains("rel=\"next\"", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var start = part.IndexOf('<');
                var end = part.IndexOf('>');
                if (start >= 0 && end > start + 1
                    && Uri.TryCreate(part[(start + 1)..end], UriKind.Absolute, out var next)
                    && next.Scheme == Uri.UriSchemeHttps
                    && string.Equals(next.Host, AdvisoriesUrl.Host, StringComparison.OrdinalIgnoreCase))
                {
                    return next;
                }
            }
        }

        return null;
    }

    private static bool MatchesPackage(JsonElement vulnerability, string packageId, string? bridgeId)
    {
        if (!vulnerability.TryGetProperty("package", out var package)
            || package.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (TryGetString(package, "ecosystem", out var ecosystem)
            && !string.Equals(ecosystem, "nuget", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!TryGetString(package, "name", out var name) || string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return string.Equals(name, packageId, StringComparison.OrdinalIgnoreCase)
            || (bridgeId is not null && string.Equals(name, bridgeId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Evaluates a GHSA comma-separated version range (e.g. <c>&gt;= 3.0.0, &lt; 3.0.2</c>, <c>= 3.0.0</c>).
    /// An unparseable clause on a matching package advisory fails closed (returns <c>true</c>) so an unexpected
    /// range format cannot silently clear a flagged package.
    /// </summary>
    internal static bool MatchesVersionRange(string version, string? range)
    {
        if (string.IsNullOrWhiteSpace(range))
        {
            return false;
        }

        var clauses = range.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (clauses.Length == 0)
        {
            return false;
        }

        foreach (var clause in clauses)
        {
            var (op, bound) = ParseClause(clause);
            if (bound == TemplateSource.SourcesVersion || !TemplateVersions.IsVersion(bound))
            {
                return true;
            }

            var cmp = TemplateVersions.CompareSemVer(version, bound);
            var ok = op switch
            {
                ">=" => cmp >= 0,
                "<=" => cmp <= 0,
                ">" => cmp > 0,
                "<" => cmp < 0,
                "=" => cmp == 0,
                _ => true,
            };
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<Stream> ReadBodyStreamAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var raw = await response.Content.ReadAsStreamAsync(ct);
        if (response.Content.Headers.ContentEncoding.Any(e => string.Equals(e, "gzip", StringComparison.OrdinalIgnoreCase)))
        {
            return new GZipStream(raw, CompressionMode.Decompress);
        }

        return raw;
    }

    private static (string Op, string Bound) ParseClause(string clause)
    {
        foreach (var op in new[] { ">=", "<=", ">", "<", "=" })
        {
            if (clause.StartsWith(op, StringComparison.Ordinal))
            {
                return (op, clause[op.Length..].Trim());
            }
        }

        return ("=", clause.Trim());
    }

    private sealed record DeprecationLookup(string? Message, string? Failure);

    /// <summary>
    /// The deprecation a registration page carries: nuget.org either embeds <c>catalogEntry</c> as an object or
    /// points to it by URL (registration leaf). A version that is merely unlisted is not flagged - it is withdrawn
    /// from search, not said to be bad, and a solution already on it stays on it.
    /// </summary>
    private async Task<DeprecationLookup> DeprecationOfAsync(JsonElement page, CancellationToken ct)
    {
        if (!page.TryGetProperty("catalogEntry", out var entry) || entry.ValueKind == JsonValueKind.Null)
        {
            return new DeprecationLookup(null, null);
        }

        if (entry.ValueKind == JsonValueKind.Object)
        {
            return new DeprecationLookup(ReadDeprecation(entry), null);
        }

        if (entry.ValueKind != JsonValueKind.String
            || !Uri.TryCreate(entry.GetString(), UriKind.Absolute, out var catalogUrl)
            || catalogUrl.Scheme != Uri.UriSchemeHttps)
        {
            return new DeprecationLookup(null, "invalid catalogEntry reference");
        }

        using var response = await http.GetAsync(catalogUrl, ct);
        if (!response.IsSuccessStatusCode)
        {
            return new DeprecationLookup(null, $"catalogEntry HTTP {(int)response.StatusCode}");
        }

        await using var body = await ReadBodyStreamAsync(response, ct);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: ct);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return new DeprecationLookup(null, "expected JSON object from catalogEntry");
        }

        return new DeprecationLookup(ReadDeprecation(document.RootElement), null);
    }

    private static string? ReadDeprecation(JsonElement catalogEntry)
    {
        if (catalogEntry.ValueKind != JsonValueKind.Object
            || !catalogEntry.TryGetProperty("deprecation", out var deprecation)
            || deprecation.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var reason = deprecation.TryGetProperty("reasons", out var reasons) && reasons.ValueKind == JsonValueKind.Array
            ? string.Join(", ", reasons.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()).OfType<string>())
            : "";
        var message = TryGetString(deprecation, "message", out var text) ? text : null;
        var says = string.Join("; ", new[] { reason, message }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return says.Length == 0 ? "the package states no reason" : says;
    }

    private static bool TryGetString(JsonElement obj, string propertyName, out string? value)
    {
        if (obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty(propertyName, out var el)
            && el.ValueKind == JsonValueKind.String)
        {
            value = el.GetString();
            return true;
        }

        value = null;
        return false;
    }
}
