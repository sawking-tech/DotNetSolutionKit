using System.IO.Compression;
using System.Net;
using System.Text;
using DotsKit.Generation;

namespace DotsKit.Tests.Generation;

/// <summary>
/// ADR-011, sections 3 and 4: cooldown quarantine, nuget.org deprecation, GitHub Security Advisories,
/// and fail-closed behavior when either lookup cannot be verified.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class ReleaseAgeTests
{
    private const string PackageId = "SawKing.DotsKit.Template";
    private const string Version = "3.0.0";
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [TestCase(TemplateSource.SourcesVersion)]
    [TestCase("2.6.0")]
    [TestCase("1.0.0")]
    public async Task Should_SkipCheck_WhenVersionIsNotPublishedOnNuGet(string version)
    {
        var calls = 0;
        using var http = Client(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });

        var reason = await new ReleaseAge(http, new FixedClock(Now)).WhyTooYoungAsync(PackageId, version, 48, false, CancellationToken.None);

        reason.ShouldBeNull();
        calls.ShouldBe(0);
    }

    [TestCase(48, 48, false, false)]
    [TestCase(72, 48, false, false)]
    [TestCase(12, 0, false, false)]
    [TestCase(12, 48, false, true)]
    [TestCase(12, 48, true, true)]
    [TestCase(47, 48, false, true)]
    public async Task Should_EnforceCooldownWindow(int ageHours, int cooldownHours, bool fromManifest, bool shouldRefuse)
    {
        var published = Now.AddHours(-ageHours);
        using var http = Client(request => Route(request, NuGetJson(published), "[]"));

        var reason = await new ReleaseAge(http, new FixedClock(Now)).WhyTooYoungAsync(PackageId, Version, cooldownHours, fromManifest, CancellationToken.None);

        if (!shouldRefuse)
        {
            reason.ShouldBeNull();
            return;
        }

        reason.ShouldNotBeNull();
        reason.ShouldContain(Version);
        if (fromManifest)
        {
            reason.ShouldNotContain("--cooldown 0");
        }
        else
        {
            reason.ShouldContain("--cooldown 0");
        }
    }

    [TestCase(0)]
    [TestCase(48)]
    public async Task Should_RefuseDeprecatedRelease_RegardlessOfCooldown(int cooldownHours)
    {
        var published = Now.AddDays(-30);
        var json = $$"""
            {
              "published": "{{published:O}}",
              "catalogEntry": {
                "deprecation": {
                  "reasons": ["CriticalBugs"],
                  "message": "compromised release"
                }
              }
            }
            """;
        using var http = Client(request => Route(request, json, "[]"));

        var reason = await new ReleaseAge(http, new FixedClock(Now)).WhyTooYoungAsync(PackageId, Version, cooldownHours, false, CancellationToken.None);

        reason.ShouldNotBeNull();
        reason.ShouldContain("deprecated on nuget.org");
        reason.ShouldContain("CriticalBugs; compromised release");
        reason.ShouldContain("ADR-011");
    }

    [TestCase("SawKing.DotsKit.Template", "= 3.0.0", 0, true)]
    [TestCase("SawKing.DotsKit.Template", ">= 3.0.0, < 3.0.2", 48, true)]
    [TestCase("SawKing.DotNetSolutionKit", "= 3.0.0", 0, true)]
    [TestCase("SawKing.DotsKit.Template", "< 3.0.0", 0, false)]
    [TestCase("SawKing.DotsKit.Template", "> 3.0.0", 0, false)]
    [TestCase("Other.Package", "= 3.0.0", 0, false)]
    [TestCase("SawKing.DotsKit.Template", "unparseable-range", 0, true)]
    [TestCase("SawKing.DotsKit.Template", "= source", 0, true)]
    public async Task Should_EnforceGitHubSecurityAdvisories(string affectedPackage, string range, int cooldownHours, bool shouldRefuse)
    {
        var published = Now.AddDays(-30);
        var advisories = $$"""
            [
              {
                "ghsa_id": "GHSA-xxxx-yyyy-zzzz",
                "state": "published",
                "summary": "Supply chain compromise",
                "vulnerabilities": [
                  {
                    "package": { "ecosystem": "nuget", "name": "{{affectedPackage}}" },
                    "vulnerable_version_range": "{{range}}"
                  }
                ]
              }
            ]
            """;
        using var http = Client(request => Route(request, NuGetJson(published), advisories));

        var reason = await new ReleaseAge(http, new FixedClock(Now)).WhyTooYoungAsync(PackageId, Version, cooldownHours, false, CancellationToken.None);

        if (!shouldRefuse)
        {
            reason.ShouldBeNull();
            return;
        }

        reason.ShouldNotBeNull();
        reason.ShouldContain("GHSA-xxxx-yyyy-zzzz");
        reason.ShouldContain("Supply chain compromise");
        reason.ShouldContain("ADR-011");
    }

    [TestCase("nuget", "http500")]
    [TestCase("nuget", "network")]
    [TestCase("nuget", "timeout")]
    [TestCase("nuget", "badjson")]
    [TestCase("nuget", "badgzip")]
    [TestCase("nuget", "non-object")]
    [TestCase("nuget", "non-string-published")]
    [TestCase("nuget", "missing-published")]
    [TestCase("nuget", "bad-catalog-url")]
    [TestCase("nuget", "http-catalog-url")]
    [TestCase("nuget", "catalog-http500")]
    [TestCase("ghsa", "http500")]
    [TestCase("ghsa", "network")]
    [TestCase("ghsa", "timeout")]
    [TestCase("ghsa", "badjson")]
    [TestCase("ghsa", "badgzip")]
    [TestCase("ghsa", "non-array")]
    public async Task Should_FailClosed_WhenLookupFails(string target, string mode)
    {
        var published = Now.AddDays(-30);
        using var http = Client(request =>
        {
            var isGhsa = request.RequestUri!.Host.Contains("github.com", StringComparison.OrdinalIgnoreCase);
            if (target == "ghsa" != isGhsa)
            {
                return Route(request, NuGetJson(published), "[]");
            }

            if (mode == "catalog-http500")
            {
                return request.RequestUri.AbsolutePath.Contains("catalog0", StringComparison.Ordinal)
                    ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    : Ok($$"""{"published":"{{published:O}}","catalogEntry":"https://api.nuget.org/v3/catalog0/leaf.json"}""");
            }

            return mode switch
            {
                "http500" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                "network" => throw new HttpRequestException("connection refused"),
                "timeout" => throw new TaskCanceledException("timeout"),
                "badjson" => Ok("<xml>not json</xml>"),
                "badgzip" => BadGzip(),
                "non-object" => Ok("[]"),
                "non-string-published" => Ok("""{"published":12345}"""),
                "missing-published" => Ok("{}"),
                "bad-catalog-url" => Ok($$"""{"published":"{{published:O}}","catalogEntry":"not-a-url"}"""),
                "http-catalog-url" => Ok($$"""{"published":"{{published:O}}","catalogEntry":"http://api.nuget.org/v3/catalog0/leaf.json"}"""),
                "non-array" => Ok("{}"),
                _ => throw new ArgumentOutOfRangeException(nameof(mode)),
            };
        });

        var reason = await new ReleaseAge(http, new FixedClock(Now)).WhyTooYoungAsync(PackageId, Version, 0, false, CancellationToken.None);

        reason.ShouldNotBeNull();
        reason.ShouldContain("ADR-011");
        reason.ShouldContain(target == "ghsa" ? "GitHub Security Advisories" : "nuget.org");
    }

    [Test]
    public async Task Should_DecompressGzippedNuGetRegistrationResponse()
    {
        var published = Now.AddDays(-10);
        var jsonBytes = Encoding.UTF8.GetBytes(NuGetJson(published));
        using var buffer = new MemoryStream();
        await using (var gzip = new GZipStream(buffer, CompressionMode.Compress, leaveOpen: true))
        {
            await gzip.WriteAsync(jsonBytes);
        }

        var compressed = buffer.ToArray();
        using var http = Client(request =>
        {
            if (request.RequestUri!.Host.Contains("github.com", StringComparison.OrdinalIgnoreCase))
            {
                return Ok("[]");
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(compressed),
            };
            response.Content.Headers.ContentEncoding.Add("gzip");
            return response;
        });

        var reason = await new ReleaseAge(http, new FixedClock(Now)).WhyTooYoungAsync(PackageId, Version, 48, false, CancellationToken.None);

        reason.ShouldBeNull();
    }

    [TestCase(false, false)]
    [TestCase(true, true)]
    public async Task Should_FollowCatalogEntryUrl_ForDeprecationStatus(bool deprecated, bool shouldRefuse)
    {
        var published = Now.AddDays(-10);
        var leafJson = $$"""
            {
              "published": "{{published:O}}",
              "catalogEntry": "https://api.nuget.org/v3/catalog0/data/leaf.json"
            }
            """;
        var catalogJson = deprecated
            ? """{"deprecation":{"reasons":["Legacy"],"message":"use 3.0.1"}}"""
            : """{"id":"SawKing.DotsKit.Template","version":"3.0.0"}""";

        using var http = Client(request =>
        {
            if (request.RequestUri!.Host.Contains("github.com", StringComparison.OrdinalIgnoreCase))
            {
                return Ok("[]");
            }

            return request.RequestUri.AbsolutePath.Contains("catalog0", StringComparison.Ordinal)
                ? Ok(catalogJson)
                : Ok(leafJson);
        });

        var reason = await new ReleaseAge(http, new FixedClock(Now)).WhyTooYoungAsync(PackageId, Version, 48, false, CancellationToken.None);

        if (!shouldRefuse)
        {
            reason.ShouldBeNull();
            return;
        }

        reason.ShouldNotBeNull();
        reason.ShouldContain("deprecated on nuget.org");
        reason.ShouldContain("Legacy; use 3.0.1");
    }

    [Test]
    public async Task Should_FollowGitHubAdvisoriesPaginationLinkHeader()
    {
        var published = Now.AddDays(-30);
        var page2 = """
            [
              {
                "ghsa_id": "GHSA-page-two0-0001",
                "state": "published",
                "summary": "Page 2 compromise",
                "vulnerabilities": [
                  {
                    "package": { "ecosystem": "nuget", "name": "SawKing.DotsKit.Template" },
                    "vulnerable_version_range": "= 3.0.0"
                  }
                ]
              }
            ]
            """;
        using var http = Client(request =>
        {
            if (!request.RequestUri!.Host.Contains("github.com", StringComparison.OrdinalIgnoreCase))
            {
                return Ok(NuGetJson(published));
            }

            if (request.RequestUri.Query.Contains("page=2", StringComparison.Ordinal))
            {
                return Ok(page2);
            }

            var first = Ok("[]");
            first.Headers.TryAddWithoutValidation("Link", """<https://api.github.com/repos/sawking-tech/DotNetSolutionKit/security-advisories?per_page=100&page=2>; rel="next" """);
            return first;
        });

        var reason = await new ReleaseAge(http, new FixedClock(Now)).WhyTooYoungAsync(PackageId, Version, 0, false, CancellationToken.None);

        reason.ShouldNotBeNull();
        reason.ShouldContain("GHSA-page-two0-0001");
        reason.ShouldContain("Page 2 compromise");
    }

    [TestCase("3.0.0", "= 3.0.0", true)]
    [TestCase("3.0.0", "3.0.0", true)]
    [TestCase("3.0.1", ">= 3.0.0, < 3.0.2", true)]
    [TestCase("3.0.2", ">= 3.0.0, < 3.0.2", false)]
    [TestCase("3.0.0-beta.1", "< 3.0.0", true)]
    [TestCase("3.0.0", "< 3.0.0", false)]
    [TestCase("3.0.0", "<= 3.0.0", true)]
    [TestCase("3.0.0", "", false)]
    public void Should_EvaluateVersionRanges(string version, string range, bool expected)
    {
        ReleaseAge.MatchesVersionRange(version, range).ShouldBe(expected);
    }

    private static HttpResponseMessage Route(HttpRequestMessage request, string nugetJson, string ghsaJson)
    {
        if (request.RequestUri!.Host.Contains("github.com", StringComparison.OrdinalIgnoreCase))
        {
            request.Headers.UserAgent.ToString().ShouldContain("dotskit");
            return Ok(ghsaJson);
        }

        return Ok(nugetJson);
    }

    private static string NuGetJson(DateTimeOffset published) => $$"""{"published":"{{published:O}}"}""";

    private static HttpResponseMessage Ok(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage BadGzip()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([0x01, 0x02, 0x03, 0x04]),
        };
        response.Content.Headers.ContentEncoding.Add("gzip");
        return response;
    }

    private static HttpClient Client(Func<HttpRequestMessage, HttpResponseMessage> answer) => new(new Canned(answer));

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class Canned(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}
