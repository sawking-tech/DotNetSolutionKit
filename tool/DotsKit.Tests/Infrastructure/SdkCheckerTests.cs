using DotsKit.Io;
using Microsoft.Extensions.DependencyInjection;

namespace DotsKit.Tests.Infrastructure;

/// <summary>
/// Parameterized tests for <see cref="DotnetSdkChecker"/>: SDK version parsing, <c>global.json</c>
/// <c>rollForward</c> semantics, runtime-only / missing SDK error messaging, and <c>--no-build</c> bypass.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class SdkCheckerTests
{
    private sealed class FakeRunner(int code, string output) : IProcessRunner
    {
        public int Calls { get; private set; }

        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string workingDirectory, CancellationToken ct,
            IReadOnlyDictionary<string, string>? environment = null, string? input = null)
        {
            Calls++;
            return Task.FromResult(new ProcessResult(code, output, ""));
        }
    }

    [TestCase("10.0.100", "latestPatch", "10.0.100", true)]
    [TestCase("10.0.100", "latestPatch", "10.0.105", true)]
    [TestCase("10.0.105", "latestPatch", "10.0.100", false)]
    [TestCase("10.0.100", "latestPatch", "10.0.200", false)]
    [TestCase("10.0.100", "latestFeature", "10.0.200", true)]
    [TestCase("10.0.100", "latestFeature", "10.1.100", false)]
    [TestCase("10.0.100", "latestMinor", "10.1.100", true)]
    [TestCase("10.0.100", "latestMinor", "11.0.100", false)]
    [TestCase("10.0.100", "latestMajor", "11.0.100", true)]
    [TestCase("10.0.100", "disable", "10.0.100", true)]
    [TestCase("10.0.100", "disable", "10.0.101", false)]
    [TestCase("10.0.100", "latestFeature", "10.0.200-preview.1", false)]
    [TestCase("10.0.100-rc.1", "latestPatch", "10.0.100", true)]
    [TestCase("10.0.100", "latestFeature", "8.0.404", false)]
    public void IsSatisfied_RespectsGlobalJsonRollForwardRules(string required, string rollForward, string installed, bool expected)
    {
        SdkVersion.TryParse(required, out var req).ShouldBeTrue();
        SdkVersion.TryParse(installed, out var inst).ShouldBeTrue();

        DotnetSdkChecker.IsSatisfied(req, rollForward, [inst]).ShouldBe(expected);
    }

    [Test]
    public void ParseInstalledSdks_ParsesStandardDotnetListSdksOutput()
    {
        const string output = """
            8.0.404 [C:\Program Files\dotnet\sdk]
            10.0.100-rc.2 [C:\Program Files\dotnet\sdk]
            10.0.102 [C:\Program Files\dotnet\sdk]
            """;

        var parsed = DotnetSdkChecker.ParseInstalledSdks(output);

        parsed.Select(v => v.ToString()).ShouldBe(["8.0.404", "10.0.100-rc.2", "10.0.102"]);
    }

    [TestCase("", "none")]
    [TestCase("8.0.404 [C:\\Program Files\\dotnet\\sdk]\n", "8.0.404")]
    public async Task EnsureSatisfiedAsync_WhenRequiredSdkMissing_ThrowsActionableOneLineRemedy(string listSdksOutput, string expectedFound)
    {
        await using var ctx = new CliTestExecutionContext();
        var runner = new FakeRunner(0, listSdksOutput);
        ctx.Register<IProcessRunner, FakeRunner>(runner);

        var templateRoot = ctx.Workspace.NewTemp("tpl-sdk");
        File.WriteAllText(Path.Combine(templateRoot, "global.json"), """
            {
              "sdk": {
                "version": "10.0.100",
                "rollForward": "latestFeature"
              }
            }
            """);

        var error = await Should.ThrowAsync<InvalidOperationException>(() =>
            ctx.ActAsync(sp => sp.GetRequiredService<ISdkChecker>().EnsureSatisfiedAsync(templateRoot, noBuild: false, CancellationToken.None)));

        error.Message.ShouldContain("10.0.100");
        error.Message.ShouldContain(expectedFound);
        error.Message.ShouldContain("https://dot.net/download/dotnet/10.0");
        error.Message.ShouldContain("--no-build");
        runner.Calls.ShouldBe(1);
    }

    [Test]
    public async Task EnsureSatisfiedAsync_WithNoBuild_SkipsCheckWithoutSpawningDotnet()
    {
        await using var ctx = new CliTestExecutionContext();
        var runner = new FakeRunner(0, "");
        ctx.Register<IProcessRunner, FakeRunner>(runner);

        var templateRoot = ctx.Workspace.NewTemp("tpl-nobuild");
        File.WriteAllText(Path.Combine(templateRoot, "global.json"), """{ "sdk": { "version": "10.0.100" } }""");

        await ctx.ActAsync(sp => sp.GetRequiredService<ISdkChecker>().EnsureSatisfiedAsync(templateRoot, noBuild: true, CancellationToken.None));

        runner.Calls.ShouldBe(0);
    }
}
