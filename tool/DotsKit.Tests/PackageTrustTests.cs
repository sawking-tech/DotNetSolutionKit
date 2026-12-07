using System.Net;
using System.Security.Cryptography;
using System.Text;
using DotsKit.Generation;

namespace DotsKit.Tests;

/// <summary>
/// ADR-011, sections 2 and 4: the hash a release carries against the package nuget.org serves, and the flag that keeps
/// a deprecated release out whatever the flags say. The network is a handler with fixed answers, so each case states
/// exactly what arrives on each channel.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class PackageTrustTests
{
    private const string PackageId = "SawKing.DotsKit.Template";
    private const string Version = "3.0.0";
    private const string Name = $"{PackageId}.{Version}.nupkg";

    private static readonly byte[] Package = Encoding.UTF8.GetBytes("the bytes of the package");

    private static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static HttpClient Client(Func<HttpRequestMessage, HttpResponseMessage> answer) => new(new Canned(answer));

    [Test]
    public async Task Should_InstallAPackage_WhenTheHashMatches()
    {
        var folder = NewFolder();
        var http = Client(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal)
            ? Ok($"{HashOf(Package)}  {Name}\n")
            : Bytes(Package));

        var (source, note) = await new PackageTrust(http).VerifiedAsync(PackageId, Version, folder, CancellationToken.None);

        note.ShouldBeNull();
        source.ShouldBe(Path.Combine(folder, Name));
        (await File.ReadAllBytesAsync(source)).ShouldBe(Package);
    }

    [Test]
    public async Task Should_StopTheRun_AndNameBothHashes_WhenTheyDiffer()
    {
        var http = Client(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal)
            ? Ok($"{new string('a', 64)}  {Name}\n")
            : Bytes(Package));

        var refused = await Should.ThrowAsync<InvalidOperationException>(
            () => new PackageTrust(http).VerifiedAsync(PackageId, Version, NewFolder(), CancellationToken.None));

        refused.Message.ShouldContain(new string('a', 64));
        refused.Message.ShouldContain(HashOf(Package));
        refused.Message.ShouldContain("does not match the hash");
    }

    [Test]
    public async Task Should_LeaveNoPackageBehind_WhenTheHashDiffers()
    {
        var folder = NewFolder();
        var http = Client(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal)
            ? Ok($"{new string('a', 64)}\n")
            : Bytes(Package));

        await Should.ThrowAsync<InvalidOperationException>(() => new PackageTrust(http).VerifiedAsync(PackageId, Version, folder, CancellationToken.None));

        Directory.EnumerateFiles(folder).ShouldBeEmpty();
    }

    [Test]
    public async Task Should_RefuseAPackage_WhenItsReleaseCarriesNoHash()
    {
        var http = Client(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : Bytes(Package));

        var refused = await Should.ThrowAsync<InvalidOperationException>(
            () => new PackageTrust(http).VerifiedAsync(PackageId, Version, NewFolder(), CancellationToken.None));

        refused.Message.ShouldContain("carries no SHA-256");
        refused.Message.ShouldContain("ADR-011");
    }

    [Test]
    public async Task Should_ReadABareHash_WithoutTheFileName()
    {
        var folder = NewFolder();
        var http = Client(request => request.RequestUri!.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal)
            ? Ok(HashOf(Package))
            : Bytes(Package));

        var (source, note) = await new PackageTrust(http).VerifiedAsync(PackageId, Version, folder, CancellationToken.None);

        note.ShouldBeNull();
        File.Exists(source).ShouldBeTrue();
    }

    [Test]
    public async Task Should_CheckAReleaseOfTheClosedLine_AgainstTheFrozenHash()
    {
        // 2.9.2 carries no hash on its release: the table stands for it, and a mismatch is a stop like any other.
        var http = Client(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent(Package) });

        await Should.ThrowAsync<InvalidOperationException>(
            () => new PackageTrust(http).VerifiedAsync("SawKing.DotNetSolutionKit", "2.9.2", NewFolder(), CancellationToken.None));
    }

    [Test]
    public async Task Should_RefuseAReleaseOfTheClosedLine_TheTableDoesNotName()
    {
        var http = Client(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var refused = await Should.ThrowAsync<InvalidOperationException>(
            () => new PackageTrust(http).VerifiedAsync("SawKing.DotNetSolutionKit", "2.9.4", NewFolder(), CancellationToken.None));

        refused.Message.ShouldContain("not a release of the 2.x line");
    }

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dotskit-trust-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static HttpResponseMessage Ok(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };

    private static HttpResponseMessage Bytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    /// <summary>An HTTP handler that answers from a function, so every case states what each channel serves.</summary>
    private sealed class Canned(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}
