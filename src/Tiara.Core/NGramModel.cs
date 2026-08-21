namespace Tiara.Core;

/// <summary>
/// Popularity-weighted letter n-gram statistics over the game dictionary (smart drop,
/// Step 26): unigram frequencies and conditional bigram probabilities, stored as
/// natural-log floats for cheap additive scoring. Built once per dictionary and shared
/// through <see cref="SmartDropPlanner"/>; it never spells words itself — it scores and
/// samples <em>letter contexts</em> so filler letters look like language without
/// repeating dictionary entries.
/// </summary>
/// <remarks>
/// Words contribute their n-grams weighted by popularity (frequency rank in the loaded
/// list): common words shape the model, a 100k-word list's long tail barely moves it.
/// Probabilities are add-α smoothed, so an unseen pair scores low but never -∞.
/// </remarks>
public sealed class NGramModel
{
    private const double SmoothAlpha = 0.1;

    private readonly float[] _logUnigram = new float[26];
    private readonly float[] _logBigram = new float[26 * 26]; // [prev * 26 + next]

    private NGramModel()
    {
    }

    /// <summary>
    /// Builds the model from a trie's words in insertion order (the dictionary file's
    /// line order = frequency rank for the shipped lists; any order works, rank 0 first
    /// is just the best popularity proxy).
    /// </summary>
    public static NGramModel Build(IEnumerable<string> words, Func<int, double>? rankWeight = null)
    {
        ArgumentNullException.ThrowIfNull(words);

        rankWeight ??= static _ => 1.0;

        var unigram = new double[26];
        var bigram = new double[26 * 26];
        var rank = 0;

        foreach (var word in words)
        {
            var weight = rankWeight(rank++);
            var previous = -1;
            foreach (var raw in word)
            {
                var c = raw is >= 'A' and <= 'Z' ? raw - 'A' : raw - 'a';
                if (c is < 0 or > 25)
                {
                    previous = -1; // non a-z in the middle: contexts do not span it
                    continue;
                }

                unigram[c] += weight;
                if (previous >= 0)
                    bigram[previous * 26 + c] += weight;
                previous = c;
            }
        }

        return FromCounts(unigram, bigram);
    }

    private static NGramModel FromCounts(double[] unigram, double[] bigram)
    {
        var model = new NGramModel();

        var total = SmoothAlpha * 26;
        foreach (var count in unigram)
            total += count;
        for (var c = 0; c < 26; c++)
            model._logUnigram[c] = (float)Math.Log((unigram[c] + SmoothAlpha) / total);

        for (var prev = 0; prev < 26; prev++)
        {
            var rowTotal = SmoothAlpha * 26;
            for (var next = 0; next < 26; next++)
                rowTotal += bigram[prev * 26 + next];

            for (var next = 0; next < 26; next++)
                model._logBigram[prev * 26 + next] =
                    (float)Math.Log((bigram[prev * 26 + next] + SmoothAlpha) / rowTotal);
        }

        return model;
    }

    /// <summary>log P(next | prev) — smoothed; letters are A–Z (case-insensitive).</summary>
    public float PairScore(char prev, char next)
    {
        var p = Index(prev);
        var n = Index(next);
        return _logBigram[p * 26 + n];
    }

    /// <summary>log P(letter) anywhere — the unigram prior; A–Z (case-insensitive).</summary>
    public float StartScore(char letter) => _logUnigram[Index(letter)];

    /// <summary>
    /// The filler score of placing <paramref name="letter"/> in a hole with the given
    /// neighbour letters. The span carries exactly eight entries in the fixed order
    /// up, left, right, down (orthogonal, weight 1.0) then the four diagonals (weight
    /// 0.6); <c>'\0'</c> marks an empty/out-of-board neighbour and is skipped. Both
    /// bigram orders score against every present neighbour, plus the unigram prior.
    /// Higher = the letter looks more like language there.
    /// </summary>
    public double ContextScore(char letter, ReadOnlySpan<char> neighbours)
    {
        var score = 0.4 * StartScore(letter);

        for (var i = 0; i < neighbours.Length && i < 8; i++)
        {
            var neighbour = neighbours[i];
            if (neighbour == '\0')
                continue;

            var weight = i < 4 ? 1.0 : 0.6;
            score += weight * (PairScore(neighbour, letter) + PairScore(letter, neighbour));
        }

        return score;
    }

    /// <summary>The neighbour-slot order <see cref="ContextScore"/> expects: orthogonal first, then diagonals.</summary>
    public static readonly (int Row, int Col)[] NeighbourOffsets =
    {
        (-1, 0), (0, -1), (0, 1), (1, 0),          // orthogonal
        (-1, -1), (-1, 1), (1, -1), (1, 1),        // diagonal
    };

    private static int Index(char letter) =>
        letter is >= 'A' and <= 'Z' ? letter - 'A' : letter is >= 'a' and <= 'z' ? letter - 'a' : 0;
}
