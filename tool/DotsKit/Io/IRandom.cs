namespace DotsKit.Io;

/// <summary>Deterministic-testable random number source.</summary>
internal interface IRandom
{
    int Next(int maxValue);
}

internal sealed class SystemRandom : IRandom
{
    public int Next(int maxValue) => Random.Shared.Next(maxValue);
}
