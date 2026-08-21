namespace Tiara.Core;

/// <summary>
/// The bag of letters spawns are drawn from (smart drop, Step 26). A bag is a
/// multiset: every character occurrence in its spec string is one weight slot, and a
/// draw is a uniform roll over the slots — the exact mechanic the engines' legacy
/// spawn loop used, so <see cref="Draw"/> with luck 0 replays the pre-smart-drop
/// game bit-for-bit for a given seed.
/// </summary>
/// <remarks>
/// The shipped default (<see cref="DefaultLetters"/>) remakes the alphabet for
/// playability: English letter frequencies ×5 with vowels landing at ≈40 % of draws
/// (Scrabble's "golden ratio") and the stalling rare letters damped to a single slot
/// each — Q, J, Z and X together make up well under 1 % of draws, so they stay
/// occasional spice instead of column killers.
/// </remarks>
public sealed class LetterBag
{
    /// <summary>
    /// E56 A42 I38 O38 N33 T33 S28 R28 L26 C19 D16 U15 M13 P13 H12 G10 B10 F7 Y9 W8
    /// K5 V4 X1 Z1 J1 Q1 — 467 slots, ≈40.5 % vowels, rare letters at 1/467 each.
    /// </summary>
    public static string DefaultLetters { get; } = new string(BuildDefaultLetters().ToArray());

    private readonly string _slots;
    private readonly int[] _counts;
    private readonly double _total;

    /// <summary>
    /// Builds a bag from a weighted spec string (each occurrence = one weight slot).
    /// Only A–Z survive; anything else throws (config validation upstream guarantees
    /// this, the bag double-checks so a hand-built context cannot smuggle junk in).
    /// </summary>
    public LetterBag(string letters)
    {
        ArgumentNullException.ThrowIfNull(letters);

        var counts = new int[26];
        foreach (var ch in letters)
        {
            if (ch is < 'A' or > 'Z')
                throw new ArgumentException($"Letter bag contains '{ch}' (U+{(int)ch:X4}); only A-Z are allowed.", nameof(letters));

            counts[ch - 'A']++;
        }

        var total = 0;
        foreach (var count in counts)
            total += count;

        if (total == 0)
            throw new ArgumentException("Letter bag is empty.", nameof(letters));

        _slots = letters;
        _counts = counts;
        _total = total;
    }

    /// <summary>One uniform draw over the weight slots — identical semantics to the legacy spawn roll.</summary>
    public char Draw(IRandom rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        return _slots[rng.Next(_slots.Length)];
    }

    /// <summary>The bag's probability of drawing <paramref name="letter"/> (0 for a letter it does not contain).</summary>
    public double ProbabilityOf(char letter) =>
        letter is >= 'A' and <= 'Z' ? _counts[letter - 'A'] / _total : 0;

    /// <summary>How many weight slots carry <paramref name="letter"/> (0 for absent letters).</summary>
    public int WeightOf(char letter) => letter is >= 'A' and <= 'Z' ? _counts[letter - 'A'] : 0;

    /// <summary>True when the bag contains <paramref name="letter"/> at all.</summary>
    public bool Contains(char letter) => WeightOf(letter) > 0;

    private static IEnumerable<char> BuildDefaultLetters()
    {
        // (letter, weight) pairs — English frequency ×5, vowels tuned to ≈40 %,
        // X/Z/J/Q damped to one slot each. See docs/SMART-DROP.md §3.
        (char Letter, int Weight)[] spec =
        {
            ('E', 56), ('A', 42), ('I', 38), ('O', 38), ('N', 33), ('T', 33),
            ('S', 28), ('R', 28), ('L', 26), ('C', 19), ('D', 16), ('U', 15),
            ('M', 13), ('P', 13), ('H', 12), ('G', 10), ('B', 10), ('Y', 9),
            ('F', 7), ('W', 8), ('K', 5), ('V', 4), ('X', 1), ('Z', 1),
            ('J', 1), ('Q', 1),
        };

        foreach (var (letter, weight) in spec)
        {
            for (var i = 0; i < weight; i++)
                yield return letter;
        }
    }
}
