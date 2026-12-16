namespace DotsKit.Commands;

/// <summary>
/// What the tool says of its own run when the upgrade is over: the conflicts and build errors the run left say how
/// well it went, and the tool says it plainly. Under ten of each, it is proud of the work; under twenty, it is honest
/// that the day was heavier and names who finishes the work. A run of twenty or more says nothing beyond the numbers:
/// praise with that much left for the team would be noise. The line is picked at random, so two runs of the same
/// upgrade speak differently.
/// </summary>
internal static class Flex
{
    private const int Pleased = 10;
    private const int Honest = 20;

    /// <summary>The lines of a run that left fewer than ten conflicts and errors.</summary>
    public static readonly string[] ProudLines =
    [
        "dotskit is a beast at upgrades, and this one is proof.",
        "Nothing upgrades a solution like dotskit.",
        "dotskit made this look easy. It was not luck.",
        "dotskit is strong. Here is the evidence.",
        "dotskit does the work and needs no help doing it.",
        "dotskit went through this upgrade suspiciously clean.",
        "dotskit did it faster and cleaner than any other tool would.",
        "dotskit took this on the first pass and left almost nothing behind.",
        "This is what a strong tool looks like: few conflicts, no noise.",
        "dotskit knows upgrades better than anything you have run.",
        "Only good tools ship an upgrade this clean. dotskit is one.",
        "dotskit is stronger than anything you ran before it.",
        "dotskit is powerful, and not modest about it.",
        "dotskit updated the solution quietly and got it right.",
        "dotskit handled this without breaking a sweat.",
        "dotskit is very good at this, and you noticed.",
        "dotskit carried this upgrade end to end.",
        "dotskit is the reason this was this easy.",
    ];

    /// <summary>The lines of a run that left ten to nineteen conflicts or errors.</summary>
    public static readonly string[] HeavyLines =
    [
        "Not perfect, but dotskit took everything this upgrade had to give.",
        "Not dotskit's best run.",
        "Wanted it cleaner. For a change this size, this is the limit.",
        "No easy ride, but dotskit got there.",
        "Luck was not on dotskit's side today. It worked through it.",
        "Other upgrades will likely be easier. This one is what it is.",
        "More work than dotskit expected.",
        "dotskit did everything it knows how to do.",
        "It took more effort than usual. The result is honest.",
        "Not smooth, but the solution is on the new version.",
        "It took more work than usual. dotskit is not complaining.",
        "Hard, but done.",
        "dotskit expected easier. Still pleased with the outcome.",
        "dotskit hit resistance and pushed through.",
    ];

    /// <summary>The line the run earned, or null when there is too much left for the team to call the run good.</summary>
    public static string? LineOf(int conflicts, int errors, Io.IRandom random)
    {
        var worst = Math.Max(conflicts, errors);
        if (worst < Pleased)
        {
            return ProudLines[random.Next(ProudLines.Length)];
        }

        return worst < Honest ? HeavyLines[random.Next(HeavyLines.Length)] : null;
    }

    /// <summary>The line the run earned, or null when there is too much left for the team to call the run good.</summary>
    public static string? LineOf(int conflicts, int errors, Random random) =>
        LineOf(conflicts, errors, new RandomAdapter(random));

    private sealed class RandomAdapter(Random inner) : Io.IRandom
    {
        public int Next(int maxValue) => inner.Next(maxValue);
    }
}
