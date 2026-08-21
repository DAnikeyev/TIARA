namespace Tiara.Core;

/// <summary>
/// How the per-move "aging" mutation behaves (Step 26). The classic rule was a random
/// over-frequent letter mutating to a random letter; the redesigned default rerolls
/// one bottom-row tile to a letter the smart-drop heuristic likes.
/// </summary>
public enum MutationMode
{
    /// <summary>No tile ever mutates.</summary>
    None,

    /// <summary>The classic Step-18 rule: a random tile of a random over-frequent letter takes a random letter.</summary>
    Random,

    /// <summary>Smart bottom-row reroll: one bottom-row tile changes to a letter chosen to create good words.</summary>
    SmartBottomRow,
}

/// <summary>
/// Game configuration edited by the Settings window and persisted as JSON
/// (camelCase, see <c>data/gameconfig.default.json</c> for the shipped shape).
/// </summary>
public sealed record GameConfig
{
    /// <summary>Board dimension N (board is N×N). Must be in [3, 20].</summary>
    public int BoardSize { get; init; } = 8;

    /// <summary>
    /// Weighted alphabet: letter frequency on the board is proportional to repetition
    /// count. Default since Step 26 is the remade smart-drop bag
    /// (<see cref="LetterBag.DefaultLetters"/>): English frequencies ×5, vowels ≈40 %,
    /// and the stalling rare letters (Q/J/Z/X) damped to one slot each — see
    /// docs/SMART-DROP.md §3.
    /// </summary>
    public string Letters { get; init; } = LetterBag.DefaultLetters;

    /// <summary>Minimum length for a swap to count as a word. Must be in [3, BoardSize*2].</summary>
    public int MinWordLength { get; init; } = 5;

    /// <summary>
    /// Path to the word list the trie is built from (relative to the app working directory).
    /// Defaults to the game-grade dictionary (Step 19): popular words, frequency-ranked,
    /// proper names structurally excluded — see <c>tools/make-wordlist.ps1</c>.
    /// </summary>
    public string WordListPath { get; init; } = "data/words-game.txt";

    /// <summary>Random seed for reproducible boards; <c>null</c> = new random seed each run.</summary>
    public int? Seed { get; init; }

    /// <summary>Board-generation retries until a board with at least one valid swap is found.</summary>
    public int SpawnAttempts { get; init; } = 60;

    /// <summary>
    /// The starting luck for the smart drop (Step 26): 0 = honest random letters,
    /// 1 = maximal bias towards long, findable words. Engines expose it as a live
    /// property (<see cref="GameEngine.Luck"/> / <see cref="WordTrailEngine.Luck"/>)
    /// so the in-game slider adjusts it without restarting; this value seeds it.
    /// Must be in [0, 1]. See docs/SMART-DROP.md.
    /// </summary>
    public double Luck { get; init; } = 0.5;

    /// <summary>
    /// The per-move aging mutation's rule (Step 26). Default
    /// <see cref="Tiara.Core.MutationMode.SmartBottomRow"/>: one bottom-row tile rerolls
    /// to a letter chosen to create good words. Also live on the engines, and
    /// independent of <see cref="Luck"/> (the two biases stack — players who want
    /// drops-only set this to <see cref="Tiara.Core.MutationMode.None"/>).
    /// </summary>
    public MutationMode MutationMode { get; init; } = MutationMode.SmartBottomRow;

    /// <summary>
    /// How many combo waves (cascade waves beyond the first) a single move may play
    /// before the engine stops starting new waves — the guarantee that no cascade
    /// runs forever. Must be in [1, 1000]. Inert while
    /// <see cref="AllowCombos"/> is false (a single-wave game has no combo waves).
    /// </summary>
    public int MaxComboWaves { get; init; } = 10;

    /// <summary>
    /// Whether a move may cascade into combo waves beyond the first (Step 23).
    /// Default true. False = strictly single-wave moves: only the swap-anchored
    /// wave-0 search resolves the move; the board is never re-scanned after
    /// falls/spawns, so words left lying on the board stay dormant until a future
    /// swap's anchored search happens to pass through one of their cells.
    /// </summary>
    public bool AllowCombos { get; init; } = true;

    /// <summary>
    /// Whether word paths may bend once (L-shaped 1–2-segment lines, Step 23).
    /// Default true. False = straight 8-direction lines only — the finder's bend
    /// branch is pruned, and every engine call site (cascade, shuffle, hints,
    /// dead-board detection) applies the same restriction.
    /// </summary>
    public bool AllowBentPaths { get; init; } = true;

    /// <summary>
    /// Whether word paths may run diagonally (Step 24). Default true (8 directions).
    /// False = orthogonal lines only (horizontal/vertical segments); combines freely
    /// with <see cref="AllowBentPaths"/> — a bent path may still bend, but every
    /// segment must be horizontal or vertical. Applies at every engine call site.
    /// </summary>
    public bool AllowDiagonals { get; init; } = true;

    /// <summary>
    /// Word-trail mode (branch <c>word-trail</c>, Step 25): how many direction changes
    /// a traced path may contain. <c>1</c> = the classic one-bend L shape;
    /// <c>null</c> = unlimited bends (free-form Boggle-style trails, this mode's
    /// default); <c>0</c> = straight lines only. Ignored by the swap-mode engine,
    /// which is governed by <see cref="AllowBentPaths"/> instead.
    /// </summary>
    public int? MaxBends { get; init; }

    /// <summary>Animation durations in milliseconds, read by the UI when playing engine events.</summary>
    public AnimationTimings AnimationMs { get; init; } = new();

    /// <summary>The factory defaults (all values at their initializers).</summary>
    public static GameConfig Default { get; } = new();

    /// <summary>
    /// Throws <see cref="ConfigException"/> with a clear message when any rule is violated:
    /// BoardSize in [3, 20]; Letters non-empty and containing only A–Z
    /// (after upper-case normalization); MinWordLength in [3, BoardSize*2];
    /// MaxComboWaves in [1, 1000]; Luck in [0, 1].
    /// </summary>
    public void Validate()
    {
        if (BoardSize is < 3 or > 20)
            throw new ConfigException($"BoardSize must be between 3 and 20, but was {BoardSize}.");

        if (string.IsNullOrEmpty(Letters))
            throw new ConfigException("Letters must not be empty.");

        foreach (var ch in Letters)
        {
            if (ch < 'A' || ch > 'Z')
                throw new ConfigException(
                    $"Letters contains '{ch}' (U+{(int)ch:X4}); only A-Z are allowed after upper-case normalization.");
        }

        if (MinWordLength < 3 || MinWordLength > BoardSize * 2)
            throw new ConfigException(
                $"MinWordLength must be between 3 and BoardSize*2 ({BoardSize * 2}), but was {MinWordLength}.");

        if (MaxComboWaves < 1 || MaxComboWaves > 1000)
            throw new ConfigException(
                $"MaxComboWaves must be between 1 and 1000, but was {MaxComboWaves}.");

        if (Luck < 0 || Luck > 1)
            throw new ConfigException($"Luck must be between 0 and 1, but was {Luck}.");
    }
}

/// <summary>Animation durations (milliseconds) for each effect the UI plays.</summary>
public sealed record AnimationTimings
{
    public int Swap { get; init; } = 180;
    public int Remove { get; init; } = 220;
    public int Fall { get; init; } = 260;
    public int Spawn { get; init; } = 200;
}

/// <summary>Thrown when a game configuration file contains invalid values or is not valid JSON.</summary>
public sealed class ConfigException : Exception
{
    public ConfigException(string message) : base(message)
    {
    }

    public ConfigException(string message, Exception inner) : base(message, inner)
    {
    }
}
