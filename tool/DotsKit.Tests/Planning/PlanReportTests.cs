using DotsKit.Io;
using DotsKit.Core.Planning;
using DotsKit.Solutions;

namespace DotsKit.Tests.Planning;

/// <summary>
/// What the plan says about a file with a wide blast radius (ADR-010): the file, the kind of influence it has, whether
/// the stage that touches it ends with a check and whether <c>--force</c> may take it whole, with the reason the
/// registry gives. The report is the only place a person learns why a merge of such a file reached further than its path.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class PlanReportTests
{
    private sealed class Lines : ITerminal
    {
        public List<string> Written { get; } = [];

        public void Info(string line) => Written.Add(line);

        public void Error(string line) => Written.Add(line);

        public bool CanAsk => true;

        public bool Confirm(string question) => true;
    }

    private static Plan WithProtected(params (string Path, ProtectedFile Entry)[] files) =>
        new("/solution", new Manifest { Template = "3.0.0", Solution = [], Services = [["--ServiceNameOrCustom", "Orders"]] }, [], MembershipChange.None,
            Protected: files.ToDictionary(f => f.Path, f => f.Entry, StringComparer.Ordinal));

    [Test]
    public void ARegisteredFile_IsShownWithItsKind_ItsCheck_AndThatForceStopsAtIt()
    {
        var lines = new Lines();
        new PlanReport(lines).Show(WithProtected(
            ("Directory.Build.props", new ProtectedFile("Directory.Build.props", FileClass.Composable, Gate: true, AllowForce: false, "every project below the root"))));

        lines.Written.ShouldContain(l => l.Contains("Directory.Build.props") && l.Contains("composable") && l.Contains("checked")
            && l.Contains("--force stops here") && l.Contains("every project below the root"));
    }

    [Test]
    public void ARegisteredFileForceMayTake_IsShownWithoutTheLineThatStopsIt()
    {
        var lines = new Lines();
        new PlanReport(lines).Show(WithProtected(
            ("docs/adr/010.md", new ProtectedFile("docs/adr/*.md", FileClass.Mergeable, Gate: false, AllowForce: true, "the ADRs"))));

        var shown = lines.Written.Where(l => l.Contains("docs/adr/010.md")).ShouldHaveSingleItem();
        shown.ShouldNotContain("--force stops here");
        shown.ShouldNotContain("checked");
    }

    [Test]
    public void APlanOfNoRegisteredFile_SaysNothingAboutThem()
    {
        var lines = new Lines();

        new PlanReport(lines).Show(WithProtected());

        lines.Written.ShouldNotContain(l => l.Contains("wide"));
    }
}
