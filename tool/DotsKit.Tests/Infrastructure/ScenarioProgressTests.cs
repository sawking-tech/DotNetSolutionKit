using DotsKit.Tests.Scenarios;

namespace DotsKit.Tests.Infrastructure;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class ScenarioProgressTests
{
    [TestCase(1, 40, false, "FirstTest", "[Scenarios] 1/40 (2%, 39 left) - ok: FirstTest")]
    [TestCase(20, 40, false, "MidTest", "[Scenarios] 20/40 (50%, 20 left) - ok: MidTest")]
    [TestCase(40, 40, false, "LastTest", "[Scenarios] 40/40 (100%, 0 left) - ok: LastTest")]
    [TestCase(10, 40, true, "BrokenTest", "[Scenarios] 10/40 (25%, 30 left) - FAILED: BrokenTest")]
    [TestCase(3, 0, false, "UnknownTotal", "[Scenarios] 3 done (ok: UnknownTotal)")]
    public void FormatProgress_renders_percentage_and_remaining_count(
        int done, int total, bool failed, string testName, string expected)
    {
        ScenarioProgressAttribute.FormatProgress(done, total, failed, testName).ShouldBe(expected);
    }
}
