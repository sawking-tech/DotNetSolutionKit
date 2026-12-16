using DotsKit.Io;
using DotsKit.Merging;

namespace DotsKit.Tests.Merging;

/// <summary>Verifies <see cref="StyleMergeDriver"/> atomic (<c>--whole</c>) merge behavior and line-ending preservation.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class StyleMergeDriverTests
{
    private sealed class UnusedMerger : ITextMerger
    {
        public Task<TextMergeResult> MergeAsync(string solution, string @base, string template, bool preferTemplate, bool markBase, CancellationToken ct) =>
            throw new InvalidOperationException("Not called for --whole.");
    }

    [Test]
    public async Task AtomicMerge_KeepsTeamEdits_WhenTemplateDidNotChange()
    {
        var dir = Folders.NewTemp("atomic-keep-team");
        var baseFile = Path.Combine(dir, "base.json");
        var oursFile = Path.Combine(dir, "ours.json");
        var theirsFile = Path.Combine(dir, "theirs.json");
        File.WriteAllText(baseFile, "{\n  \"sdk\": \"10.0.100\"\n}\n");
        File.WriteAllText(oursFile, "{\n  \"sdk\": \"10.0.101\"\n}\n");
        File.WriteAllText(theirsFile, "{\n  \"sdk\": \"10.0.100\"\n}\n");

        var code = await new StyleMergeDriver(new UnusedMerger())
            .RunAsync([baseFile, oursFile, theirsFile, "global.json", StyleMergeDriver.WholeFlag], CancellationToken.None);

        code.ShouldBe(0);
        File.ReadAllText(oursFile).ShouldBe("{\n  \"sdk\": \"10.0.101\"\n}\n");
    }

    [Test]
    public async Task AtomicMerge_PreservesSolutionLineEndings_InConflictMarkers()
    {
        var dir = Folders.NewTemp("atomic-lf");
        var baseFile = Path.Combine(dir, "base.json");
        var oursFile = Path.Combine(dir, "ours.json");
        var theirsFile = Path.Combine(dir, "theirs.json");
        File.WriteAllText(baseFile, "{\"v\":1}\n");
        File.WriteAllText(oursFile, "{\"v\":2}\n");
        File.WriteAllText(theirsFile, "{\"v\":3}\n");

        var code = await new StyleMergeDriver(new UnusedMerger())
            .RunAsync([baseFile, oursFile, theirsFile, "global.json", StyleMergeDriver.WholeFlag], CancellationToken.None);

        code.ShouldBe(1);
        var text = File.ReadAllText(oursFile);
        text.ShouldContain("<<<<<<< solution\n");
        text.ShouldNotContain("\r\n");
    }
}
