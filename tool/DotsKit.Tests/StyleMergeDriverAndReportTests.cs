using DotsKit.Commands;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Planning;
using DotsKit.Solutions;

namespace DotsKit.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class StyleMergeDriverAndReportTests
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

    [Test]
    public void UpgradeReport_WritesTheSolutionBuilds_WhenBuildSucceeded()
    {
        var root = Folders.NewTemp("upgrade-report-green");
        var manifest = new Manifest { Template = "4.0.0", Solution = ["-N", "A", "-P", "B"], Services = [["-S", "Orders"]] };
        var plan = new Plan(root, manifest, [new Change("Dockerfile", ChangeKind.Update, new FileText("FROM x\n", false), "changed")], MembershipChange.None);

        var reportPath = UpgradeReport.Write(plan, WriteResult.Nothing, new ProcessResult(0, "Build succeeded.\n    0 Warning(s)\n    0 Error(s)\n", ""));

        reportPath.ShouldNotBeNull();
        File.ReadAllText(reportPath).ShouldContain("the solution builds");
    }

    [Test]
    public void UpgradeReport_WritesRawOutput_WhenBuildFailedWithoutMsBuildErrorLines()
    {
        var root = Folders.NewTemp("upgrade-report-red");
        var manifest = new Manifest { Template = "4.0.0", Solution = ["-N", "A", "-P", "B"], Services = [["-S", "Orders"]] };
        var plan = new Plan(root, manifest, [new Change("Dockerfile", ChangeKind.Update, new FileText("FROM x\n", false), "changed")], MembershipChange.None);

        var reportPath = UpgradeReport.Write(plan, WriteResult.Nothing, new ProcessResult(1, "The SDK 'Microsoft.NET.Sdk' could not be found.", ""));

        reportPath.ShouldNotBeNull();
        var text = File.ReadAllText(reportPath);
        text.ShouldNotContain("the solution builds");
        text.ShouldContain("The SDK 'Microsoft.NET.Sdk' could not be found.");
    }
}
