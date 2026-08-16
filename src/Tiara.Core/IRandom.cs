namespace Tiara.Core;

/// <summary>
/// Minimal random-source abstraction so board generation is deterministic under a
/// chosen seed: tests and <see cref="GameConfig.Seed"/> plug a seeded
/// <see cref="StandardRandom"/>, the app otherwise uses a time-seeded one.
/// </summary>
public interface IRandom
{
    /// <summary>Returns a uniformly random integer in [0, <paramref name="maxValue"/>).</summary>
    int Next(int maxValue);
}

/// <summary>Default <see cref="IRandom"/> implementation: a thin wrapper over <see cref="Random"/>.</summary>
public sealed class StandardRandom : IRandom
{
    private readonly Random _random;

    /// <summary>Time-seeded — a different sequence on every run.</summary>
    public StandardRandom()
        : this(new Random())
    {
    }

    /// <summary>Explicit seed — the same seed always yields the same sequence.</summary>
    public StandardRandom(int seed)
        : this(new Random(seed))
    {
    }

    /// <summary>Wraps an existing <see cref="Random"/> instance.</summary>
    public StandardRandom(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        _random = random;
    }

    public int Next(int maxValue) => _random.Next(maxValue);
}
