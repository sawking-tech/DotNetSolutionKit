using DotsKit.Tests.Scenarios;
using NUnit.Framework.Interfaces;

[assembly: ScenarioProgress]

namespace DotsKit.Tests.Scenarios;

/// <summary>
/// Writes concise progress lines (<c>[Scenarios] 15/44 (34%, 29 left)</c>) to <see cref="TestContext.Progress"/>
/// during long-running scenario runs so CI logs show live completion percentage without flooding output on unit tests.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class ScenarioProgressAttribute : Attribute, ITestAction
{
    private const int ReportInterval = 5;
    private const string CategoryKey = "Category";
    private const string TotalEnvVar = "DOTSKIT_SCENARIO_TOTAL";

    private int total;
    private int completed;

    public ActionTargets Targets => ActionTargets.Suite | ActionTargets.Test;

    public void BeforeTest(ITest test)
    {
        if (test.IsSuite && test.Parent is null)
        {
            var expected = int.TryParse(Environment.GetEnvironmentVariable(TotalEnvVar), out var envTotal) && envTotal > 0
                ? envTotal
                : CountScenarioTests(test, inScenario: false);
            Volatile.Write(ref total, expected);
            Volatile.Write(ref completed, 0);
        }
    }

    public void AfterTest(ITest test)
    {
        if (test.IsSuite || !IsScenarioTest(test))
        {
            return;
        }

        var done = Interlocked.Increment(ref completed);
        var expected = Volatile.Read(ref total);
        var failed = TestContext.CurrentContext.Result.Outcome.Status == TestStatus.Failed;
        if (failed || done == 1 || done % ReportInterval == 0 || (expected > 0 && done >= expected))
        {
            TestContext.Progress.WriteLine(FormatProgress(done, expected, failed, test.Name));
        }
    }

    internal static string FormatProgress(int done, int total, bool failed, string testName)
    {
        var status = failed ? "FAILED" : "ok";
        if (total <= 0)
        {
            return $"[Scenarios] {done} done ({status}: {testName})";
        }

        var clamped = Math.Min(done, total);
        var percent = (int)Math.Round(clamped * 100.0 / total);
        var left = Math.Max(0, total - done);
        return $"[Scenarios] {done}/{total} ({percent}%, {left} left) - {status}: {testName}";
    }

    private static int CountScenarioTests(ITest node, bool inScenario)
    {
        var scenario = inScenario || HasScenarioCategory(node);
        if (!node.IsSuite)
        {
            return scenario ? 1 : 0;
        }

        var count = 0;
        foreach (var child in node.Tests)
        {
            count += CountScenarioTests(child, scenario);
        }

        return count;
    }

    private static bool IsScenarioTest(ITest test)
    {
        for (var current = test; current is not null; current = current.Parent)
        {
            if (HasScenarioCategory(current))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasScenarioCategory(ITest test)
    {
        if (!test.Properties.ContainsKey(CategoryKey))
        {
            return false;
        }

        foreach (var value in test.Properties[CategoryKey])
        {
            if (string.Equals(value?.ToString(), Sandbox.Category, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
