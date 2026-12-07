namespace DotsKit.Generation;

/// <summary>
/// ADR-011, section 3: how long a release waits before a solution takes it. The manifest's value is the team's and is
/// raised, never lowered: below the tool's own 48 it is the tool's that stands. <c>--cooldown</c> is the command's word
/// for this run: 0 skips the wait, and any other value is a floor the tool's own still raises.
/// </summary>
internal sealed record Cooldown
{
    public Cooldown(int hours, bool fromManifest)
    {
        Hours = hours;
        FromManifest = fromManifest;
    }

    public Cooldown(int? manifestHours, int? optionHours)
        : this(Effective(manifestHours, optionHours), optionHours is null && manifestHours is not null)
    {
    }

    /// <summary>The hours this run holds a release for; 0 skips the wait.</summary>
    public int Hours { get; }

    /// <summary>The value came from the manifest, so the tool gives no advice on how to skip it.</summary>
    public bool FromManifest { get; }

    private static int Effective(int? manifestHours, int? optionHours)
    {
        if (optionHours is 0)
        {
            return 0;
        }

        var floor = Math.Max(manifestHours ?? 0, optionHours ?? 0);
        return Math.Max(floor, ReleaseAge.DefaultHours);
    }
}
