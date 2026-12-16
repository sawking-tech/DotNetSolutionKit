using DotsKit.Generation;

namespace DotsKit.Tests.Generation;

/// <summary>
/// ADR-011, section 3: how a run resolves the cooldown - the manifest's value raised, the tool's own floor, and the
/// command's own word for this run.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class CooldownTests
{
    [TestCase(null, null, 48, false)]
    [TestCase(168, null, 168, true)]
    [TestCase(168, 72, 168, false)]
    [TestCase(1, 2, 48, false)]
    [TestCase(null, 2, 48, false)]
    [TestCase(168, 0, 0, false)]
    [TestCase(null, 0, 0, false)]
    [TestCase(null, 96, 96, false)]
    public void Should_ResolveTheCooldownOfARun(int? manifestHours, int? optionHours, int hours, bool fromManifest)
    {
        var cooldown = new Cooldown(manifestHours, optionHours);

        cooldown.Hours.ShouldBe(hours);
        cooldown.FromManifest.ShouldBe(fromManifest);
    }

    [Test]
    public void MissingCooldownValue_SuggestsZeroHours()
    {
        var error = Should.Throw<ArgumentException>(() => Options.Parse(["--cooldown"]));

        error.Message.ShouldContain("--cooldown 0");
    }
}
