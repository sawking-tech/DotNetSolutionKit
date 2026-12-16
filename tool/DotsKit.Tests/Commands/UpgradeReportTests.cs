using DotsKit.Commands;
using DotsKit.Io;
using DotsKit.Merging;
using DotsKit.Core.Planning;
using DotsKit.Solutions;

namespace DotsKit.Tests.Commands;

/// <summary>Verifies <see cref="UpgradeReport"/> build status rendering for green and non-MSBuild red builds.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class UpgradeReportTests
{
    [TestCase(0, "Build succeeded.\n    0 Warning(s)\n    0 Error(s)\n", "the solution builds", null)]
    [TestCase(1, "The SDK 'Microsoft.NET.Sdk' could not be found.", "The SDK 'Microsoft.NET.Sdk' could not be found.", "the solution builds")]
    public void Write_RendersExpectedBuildSection(int exitCode, string output, string expectedText, string? forbiddenText)
    {
        var root = Folders.NewTemp("upgrade-report");
        var manifest = new Manifest { Template = "4.0.0", Solution = ["-N", "A", "-P", "B"], Services = [["-S", "Orders"]] };
        var plan = new Plan(root, manifest, [new Change("Dockerfile", ChangeKind.Update, new FileText("FROM x\n", false), "changed")], MembershipChange.None);

        var reportPath = UpgradeReport.Write(plan, WriteResult.Nothing, new ProcessResult(exitCode, output, ""));

        reportPath.ShouldNotBeNull();
        var text = File.ReadAllText(reportPath);
        text.ShouldContain(expectedText);
        if (forbiddenText is not null)
        {
            text.ShouldNotContain(forbiddenText);
        }
    }
}
