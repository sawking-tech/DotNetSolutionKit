using DotsKit.Commands;

namespace DotsKit.Tests.Commands;

/// <summary>
/// The line the finished upgrade says, by the conflicts and errors it left, and the cooldown that decides whether a
/// release is taken at all. Each case names its own input and its own expected line: a group reached by "some line of
/// it" passes where all its lines but one are dead.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class FlexTests
{
    /// <summary>The seed the cases draw with; the same seed picks the same line on every run.</summary>
    private const int Seed = 12345;

    [TestCase(0, 0)]
    [TestCase(1, 0)]
    [TestCase(9, 9)]
    [TestCase(0, 9)]
    public void Should_SayAProudLine_UnderTen(int conflicts, int errors)
    {
        var line = Flex.LineOf(conflicts, errors, new Random(Seed));

        line.ShouldBe(Flex.ProudLines[new Random(Seed).Next(Flex.ProudLines.Length)]);
    }

    [TestCase(10, 10)]
    [TestCase(10, 0)]
    [TestCase(19, 19)]
    [TestCase(0, 19)]
    [TestCase(1, 15)]
    [TestCase(15, 1)]
    public void Should_SayAnHonestLine_FromTenToUnderTwenty(int conflicts, int errors)
    {
        var line = Flex.LineOf(conflicts, errors, new Random(Seed));

        line.ShouldBe(Flex.HeavyLines[new Random(Seed).Next(Flex.HeavyLines.Length)]);
    }

    [TestCase(20, 20)]
    [TestCase(20, 0)]
    [TestCase(0, 20)]
    [TestCase(59, 59)]
    public void Should_SayNothing_FromTwentyOn(int conflicts, int errors)
    {
        Flex.LineOf(conflicts, errors, new Random(Seed)).ShouldBeNull();
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(17)]
    public void Should_PickTheLineTheDrawNames_OfTheProudGroup(int pick)
    {
        var line = Flex.ProudLines[pick];

        Flex.LineOf(0, 0, new Draws(pick)).ShouldBe(line);
    }

    [TestCase(0)]
    [TestCase(5)]
    [TestCase(13)]
    public void Should_PickTheLineTheDrawNames_OfTheHonestGroup(int pick)
    {
        var line = Flex.HeavyLines[pick];

        Flex.LineOf(12, 12, new Draws(pick)).ShouldBe(line);
    }

    [Test]
    public void Should_HoldEighteenProudLinesAndFourteenHonestOnes()
    {
        Flex.ProudLines.Length.ShouldBe(18);
        Flex.HeavyLines.Length.ShouldBe(14);
    }

    /// <summary>A fixed draw for the cases: the line at the pick given is the one taken.</summary>
    private sealed class Draws(int pick) : Random
    {
        private readonly int _pick = pick;

        public override int Next(int maxValue) => _pick % maxValue;
    }
}
