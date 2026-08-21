namespace Tiara.Core;

/// <summary>One planned falling letter: the cell it will land in and the letter itself.</summary>
public readonly record struct PlannedLetter(int Row, int Col, char Letter);

/// <summary>
/// Everything one planner call needs (smart drop, Step 26): the seeded random source,
/// the live luck (0…1), the game's word/path rules the placed words must satisfy, and
/// the bag fallback letters are drawn from. <see cref="MaxWordLength"/> caps how long a
/// placed word may be; 0 lets the planner derive it from luck (≈6 at low luck up to 15
/// at luck 1 — see docs/SMART-DROP.md §7).
/// </summary>
public sealed record DropContext(
    IRandom Rng,
    double Luck,
    int MinWordLength,
    bool AllowDiagonals,
    int? MaxBends,
    LetterBag Bag,
    int MaxWordLength = 0)
{
    /// <summary>The effective template-length cap: the explicit value, or the luck-derived default.</summary>
    public int EffectiveMaxWordLength => MaxWordLength > 0
        ? MaxWordLength
        : Math.Clamp(6 + (int)Math.Ceiling(9.0 * Math.Clamp(Luck, 0, 1)), 6, 15);
}

/// <summary>
/// The smart-drop planner (Step 26): chooses the letters that fall so the board tends
/// to contain many findable, long (6+) and winding words — how strongly is set by the
/// live <see cref="DropContext.Luck"/> blend (0 = pure bag random with the legacy draw
/// semantics, 1 = maximal bias). Full design and rationale: <c>docs/SMART-DROP.md</c>.
/// </summary>
/// <remarks>
/// <para>
/// Spawn refills run a trie-pruned DFS in which the empty cells are wildcards: it
/// enumerates every dictionary word that could be traced under the game's path rules
/// once the holes take letters (fixed letters stay — "substitutions" like STR_NG + G
/// are found the same way), scores the candidates (length dominates, popularity and
/// new-letter fraction refine, recently played words are penalized) and soft-max
/// samples one by luck. Leftover holes are filled by the n-gram model. Initial boards
/// are seeded constructively word-first (the wildcard search would explode on an empty
/// board), and the bottom-row reroll reuses the same search anchored at each bottom cell.
/// </para>
/// <para>
/// Every search is bounded by a deterministic node budget (no clock in the normal
/// path) and all randomness flows through the injected <see cref="IRandom"/>. One
/// planner instance per engine — the anti-repetition memory is per-game session
/// state. Instance members are not thread-safe; engines are single-threaded per game.
/// </para>
/// </remarks>
public sealed class SmartDropPlanner
{
    /// <summary>Wildcard-search node budget for one spawn placement round — keeps a 7×7 refill well inside 100 ms.</summary>
    private const int SpawnSearchBudget = 300_000;

    /// <summary>Total node budget the bottom-row reroll may spend across all of its anchored searches.</summary>
    private const int RerollSearchBudget = 240_000;

    /// <summary>Candidates beyond this are pointless choice — the search stops recording early.</summary>
    private const int MaxCandidates = 150;

    /// <summary>How many placed/played words the anti-repetition penalty remembers.</summary>
    private const int RecentWordsCapacity = 64;

    /// <summary>Soft-max draws keep at most this many top candidates.</summary>
    private const int SoftmaxWidth = 24;

    /// <summary>Roll resolution for probability helper <see cref="Roll"/> — 10⁶ steps of luck granularity.</summary>
    private const int RollScale = 1_000_000;

    /// <summary>Row offsets of the 8 step directions; direction 7-i is the opposite of i (matches WordFinder).</summary>
    private static readonly int[] DR = { -1, -1, -1, 0, 0, 1, 1, 1 };

    /// <summary>Column offsets of the 8 step directions; see <see cref="DR"/> for the ordering invariant.</summary>
    private static readonly int[] DC = { -1, 0, 1, -1, 1, -1, 0, 1 };

    /// <summary>The orthogonal direction subset, used when diagonals are disabled.</summary>
    private static readonly int[] OrthogonalDirections = { 1, 3, 4, 6 };

    private readonly Trie _trie;
    private readonly List<string> _words;                 // insertion order = frequency rank
    private readonly Dictionary<string, int> _rankByWord;
    private readonly List<int>[] _wordsByLength;          // length → indices into _words
    private readonly NGramModel _ngrams;

    private readonly object _recentLock = new();
    private readonly LinkedList<string> _recentWords = new();
    private readonly HashSet<string> _recentSet = new(StringComparer.Ordinal);

    /// <summary>
    /// Precomputes everything reused across calls: the word list in insertion order
    /// (the frequency rank for shipped lists), the rank lookup, words bucketed by
    /// length for seeded placement, and the n-gram filler model (popularity-weighted).
    /// </summary>
    /// <remarks>
    /// One planner per engine, deliberately: the anti-repetition memory is per-game
    /// session state (two engines over the same trie are two different games and
    /// must not share vocabulary memories — that would also break seeded
    /// reproducibility of parallel engines).
    /// </remarks>
    public SmartDropPlanner(Trie trie)
    {
        ArgumentNullException.ThrowIfNull(trie);
        _trie = trie;
        _words = new List<string>(trie.Words);
        _rankByWord = new Dictionary<string, int>(_words.Count, StringComparer.Ordinal);
        _wordsByLength = new List<int>[Math.Clamp(trie.MaxDepth, 1, 32) + 1];
        for (var i = 0; i < _wordsByLength.Length; i++)
            _wordsByLength[i] = new List<int>();

        for (var rank = 0; rank < _words.Count; rank++)
        {
            var word = _words[rank];
            _rankByWord[word] = rank;

            if (word.Length < _wordsByLength.Length)
                _wordsByLength[word.Length].Add(rank);
        }

        _ngrams = NGramModel.Build(_words, rank => 1.0 / (1.0 + rank / 2000.0));
    }

    /// <summary>
    /// Feeds the anti-repetition memory: every word the player clears and every word
    /// the planner places lands here, so later placements avoid replaying the session's
    /// recent vocabulary (×0.12 score penalty, see <see cref="ScoreCandidate"/>).
    /// </summary>
    public void NoteWordPlayed(string word)
    {
        if (string.IsNullOrEmpty(word))
            return;

        lock (_recentLock)
        {
            if (!_recentSet.Add(word))
                return;

            _recentWords.AddLast(word);
            while (_recentWords.Count > RecentWordsCapacity)
            {
                _recentSet.Remove(_recentWords.First!.Value);
                _recentWords.RemoveFirst();
            }
        }
    }

    // ---- spawn refill ----------------------------------------------------------

    /// <summary>
    /// Chooses the letter for every null cell of <paramref name="board"/> (the holes
    /// gravity left at the column tops), returned in the engines' spawn order
    /// (column-major, top → bottom within the column). Luck ≤ 0 short-circuits into
    /// pure bag draws with the legacy roll semantics; otherwise word templates are
    /// placed and the remaining holes filled by the n-gram model, with a light
    /// multi-start on small boards keeping the better plan. The board is only read —
    /// the caller installs the tiles.
    /// </summary>
    public IReadOnlyList<PlannedLetter> PlanSpawn(Board board, DropContext ctx)
    {
        ArgumentNullException.ThrowIfNull(board);
        Validate(ctx);

        var holes = CollectHoles(board);
        if (holes.Count == 0)
            return Array.Empty<PlannedLetter>();

        if (ctx.Luck <= 0)
        {
            var random = new List<PlannedLetter>(holes.Count);
            foreach (var (row, col) in holes)
                random.Add(new PlannedLetter(row, col, ctx.Bag.Draw(ctx.Rng)));
            return random;
        }

        var restarts = board.Size <= 6 && ctx.Luck >= 0.5 ? 2 : 1;
        var best = PlanSpawnOnce(board, holes, ctx);
        for (var i = 1; i < restarts; i++)
        {
            var other = PlanSpawnOnce(board, holes, ctx);
            if (other.Score > best.Score)
                best = other;
        }

        return best.Letters;
    }

    /// <summary>One complete refill plan plus its quality score (multi-start comparison key).</summary>
    private readonly record struct Plan(IReadOnlyList<PlannedLetter> Letters, double Score);

    /// <summary>
    /// One spawn plan: up to <c>maxPlacements</c> word templates (soft-max sampled by
    /// luck from the wildcard search's candidates — the second round sees the first
    /// word's letters as fixed, so the two words can interlock), then n-gram filler
    /// for every hole still open, all in deterministic rng order.
    /// </summary>
    private Plan PlanSpawnOnce(Board board, IReadOnlyList<(int Row, int Col)> holes, DropContext ctx)
    {
        var assigned = new Dictionary<(int Row, int Col), char>();
        var score = 0.0;
        var attemptProbability = Math.Min(1.0, 1.7 * ctx.Luck);
        var maxPlacements = ctx.Luck >= 0.4 ? 2 : 1;
        var placements = 0;

        while (placements < maxPlacements
            && assigned.Count < holes.Count
            && Roll(ctx.Rng, attemptProbability))
        {
            var snapshot = Snapshot(board, assigned, unassignedAreWildcards: true);
            var anchors = AnchorMask(board.Size, holes, assigned);
            var search = new BoardSearch(_trie, snapshot, anchors, requireWildcard: true, AllowedLetters(ctx.Bag),
                ctx.AllowDiagonals, ctx.MaxBends, ctx.MinWordLength,
                Math.Min(ctx.EffectiveMaxWordLength, _trie.MaxDepth), SpawnSearchBudget, DedupeMode.ByWord);
            search.Run();
            if (search.Results.Count == 0)
                break;

            var scored = new List<(Candidate Candidate, double Score)>(search.Results.Count);
            foreach (var candidate in search.Results)
                scored.Add((candidate, ScoreCandidate(candidate)));

            // Descending by score; the search emits candidates in a deterministic order,
            // so equally scored ones keep their relative order run-to-run.
            scored.Sort(static (a, b) => b.Score.CompareTo(a.Score));

            var pick = SoftmaxSample(scored, ctx.Luck, ctx.Rng);
            ApplyPlacement(pick.Candidate, snapshot, assigned);
            NoteWordPlayed(pick.Candidate.Word);
            score += pick.Score;
            placements++;
        }

        var letters = new List<PlannedLetter>(holes.Count);
        foreach (var (row, col) in holes)
        {
            if (!assigned.TryGetValue((row, col), out var letter))
            {
                letter = FillHole(board, row, col, assigned, ctx);
                assigned[(row, col)] = letter;
            }

            letters.Add(new PlannedLetter(row, col, letter));
        }

        return new Plan(letters, score);
    }

    /// <summary>
    /// The candidate scoring function (the "fitness" in docs/SMART-DROP.md §5):
    /// <c>len^2.6 · popularity · newness · repeatPenalty</c>. Length dominates so a
    /// 9-letter word outscores ~6 six-letter ones; popularity keeps placed words
    /// recognizable; new-letter fraction prefers words the refill actually builds
    /// (substitutions still score 0.45+); the recency penalty blocks replays.
    /// </summary>
    private double ScoreCandidate(Candidate candidate)
    {
        var len = candidate.Word.Length;
        var lengthWeight = Math.Pow(len, 2.6);
        _rankByWord.TryGetValue(candidate.Word, out var rank);
        var popularity = 1.0 / (1.0 + rank / 2500.0);
        var newness = 0.45 + 0.55 * (candidate.WildcardsOnPath / (double)len);

        double repeat;
        lock (_recentLock)
            repeat = _recentSet.Contains(candidate.Word) ? 0.12 : 1.0;

        return lengthWeight * popularity * newness * repeat;
    }

    /// <summary>
    /// Soft-max pick among the top <see cref="SoftmaxWidth"/> scored candidates with a
    /// luck-driven temperature: luck 1 ≈ argmax among near-ties, lower luck spreads the
    /// draw over the top couple dozen — the knob that makes the bias feel like luck
    /// instead of a script.
    /// </summary>
    private static (Candidate Candidate, double Score) SoftmaxSample(
        List<(Candidate Candidate, double Score)> sorted, double luck, IRandom rng)
    {
        var width = Math.Min(SoftmaxWidth, sorted.Count);
        var temperature = Math.Max(0.01, 0.05 + 0.6 * (1.0 - luck));
        var max = sorted[0].Score;

        Span<double> weights = width <= 128 ? stackalloc double[width] : new double[width];
        var sum = 0.0;
        for (var i = 0; i < width; i++)
        {
            var weight = Math.Exp((sorted[i].Score - max) / temperature);
            weights[i] = weight;
            sum += weight;
        }

        var roll = rng.Next(RollScale) / (double)RollScale * sum;
        for (var i = 0; i < width; i++)
        {
            roll -= weights[i];
            if (roll <= 0)
                return sorted[i];
        }

        return sorted[0];
    }

    /// <summary>Writes the chosen candidate's letters into the holes it covers (fixed cells already match by construction).</summary>
    private static void ApplyPlacement(
        Candidate candidate, char[,] snapshot, Dictionary<(int Row, int Col), char> assigned)
    {
        for (var i = 0; i < candidate.Path.Count; i++)
        {
            var (row, col) = candidate.Path[i];
            if (snapshot[row, col] != '\0')
                continue; // fixed (or already placed) cell — the word matched it, nothing to assign

            assigned[(row, col)] = char.ToUpperInvariant(candidate.Word[i]);
        }
    }

    /// <summary>
    /// Fills one hole statistically (docs/SMART-DROP.md §4): sample a handful of bag
    /// letters, score each by n-gram context (neighbour bigrams both ways + priors),
    /// keep one with luck-sharpened weights. Never argmax below luck 1 — filler stays varied.
    /// </summary>
    private char FillHole(Board board, int row, int col, Dictionary<(int Row, int Col), char> assigned, DropContext ctx)
    {
        Span<char> neighbours = stackalloc char[8];
        CollectNeighbours(board, row, col, assigned, neighbours);
        return SampleContextLetter(neighbours, ctx);
    }

    private static void CollectNeighbours(
        Board board, int row, int col, Dictionary<(int Row, int Col), char> assigned, Span<char> neighbours)
    {
        var offsets = NGramModel.NeighbourOffsets;
        for (var i = 0; i < offsets.Length; i++)
        {
            var (r, c) = (row + offsets[i].Row, col + offsets[i].Col);
            if (r < 0 || r >= board.Size || c < 0 || c >= board.Size)
            {
                neighbours[i] = '\0';
                continue;
            }

            if (board[r, c] is { } tile)
                neighbours[i] = tile.Letter;
            else
                neighbours[i] = assigned.TryGetValue((r, c), out var planned) ? planned : '\0';
        }
    }

    /// <summary>Draws <c>8</c> bag letters for the hole and soft-max keeps one by context score, greed rising with luck.</summary>
    private char SampleContextLetter(ReadOnlySpan<char> neighbours, DropContext ctx)
    {
        const int samples = 8;
        Span<char> drawn = stackalloc char[samples];
        Span<double> scores = stackalloc double[samples];

        for (var i = 0; i < samples; i++)
        {
            var letter = ctx.Bag.Draw(ctx.Rng);
            drawn[i] = letter;
            scores[i] = _ngrams.ContextScore(letter, neighbours)
                + 0.3 * Math.Log(ctx.Bag.ProbabilityOf(letter) + 1e-4);
        }

        var greed = 0.05 + 0.9 * ctx.Luck;
        var max = scores[0];
        foreach (var s in scores)
            max = Math.Max(max, s);

        Span<double> weights = stackalloc double[samples];
        var sum = 0.0;
        for (var i = 0; i < samples; i++)
        {
            weights[i] = Math.Exp((scores[i] - max) * greed);
            sum += weights[i];
        }

        var roll = ctx.Rng.Next(RollScale) / (double)RollScale * sum;
        for (var i = 0; i < samples; i++)
        {
            roll -= weights[i];
            if (roll <= 0)
                return drawn[i];
        }

        return drawn[0];
    }

    /// <summary>Collects every null cell in engine spawn order: column 0 → N-1, top → bottom.</summary>
    private static List<(int Row, int Col)> CollectHoles(Board board)
    {
        var holes = new List<(int Row, int Col)>();
        for (var col = 0; col < board.Size; col++)
        {
            for (var row = 0; row < board.Size; row++)
            {
                if (board[row, col] is null)
                    holes.Add((row, col));
            }
        }

        return holes;
    }

    /// <summary>
    /// Lower-case letter snapshot of the board for the searches: fixed tiles keep
    /// their letter, holes yet to be planned are '\0' wildcards, and holes already
    /// assigned this refill are fixed at their planned letter (so the second placed
    /// word can interlock with the first).
    /// </summary>
    private static char[,] Snapshot(Board board, Dictionary<(int Row, int Col), char> assigned, bool unassignedAreWildcards)
    {
        var size = board.Size;
        var snapshot = new char[size, size];
        for (var row = 0; row < size; row++)
        {
            for (var col = 0; col < size; col++)
            {
                char letter = '\0';
                if (board[row, col] is { } tile)
                    letter = tile.Letter;
                else if (assigned.TryGetValue((row, col), out var planned))
                    letter = planned;

                snapshot[row, col] = letter == '\0' && !unassignedAreWildcards ? '?' : char.ToLowerInvariant(letter);
            }
        }

        return snapshot;
    }

    private static bool[,] AnchorMask(int size, IReadOnlyList<(int Row, int Col)> holes, Dictionary<(int Row, int Col), char> assigned)
    {
        var mask = new bool[size, size];
        foreach (var (row, col) in holes)
        {
            if (!assigned.ContainsKey((row, col)))
                mask[row, col] = true;
        }

        return mask;
    }

    /// <summary>Probability roll through the seeded rng — the single random source keeps games reproducible.</summary>
    private static bool Roll(IRandom rng, double probability)
    {
        if (probability <= 0)
            return false;
        if (probability >= 1)
            return true;

        return rng.Next(RollScale) < probability * RollScale;
    }

    /// <summary>
    /// The alphabet mask the searches respect: wildcards may only take letters the bag
    /// can actually draw, so a placed word never introduces a letter the configured
    /// game could not have spawned (also a healthy search prune).
    /// </summary>
    private static bool[] AllowedLetters(LetterBag bag)
    {
        var allowed = new bool[26];
        for (var letter = 'A'; letter <= 'Z'; letter++)
            allowed[letter - 'A'] = bag.Contains(letter);
        return allowed;
    }

    // ---- initial-board seeding -------------------------------------------------

    /// <summary>
    /// Plans a whole starting board (docs/SMART-DROP.md §5, "Initial boards"):
    /// constructively lays <c>round(0.6·size·luck)</c> dictionary words along random
    /// rule-legal paths (word-first — the wildcard search would explode on an empty
    /// board), then fills the rest with the n-gram filler. Luck ≤ 0 returns pure bag
    /// draws in row-major order, matching the legacy generator exactly.
    /// </summary>
    public char[,] PlanBoardLetters(int size, DropContext ctx)
    {
        if (size < 1)
            throw new ArgumentOutOfRangeException(nameof(size));
        Validate(ctx);

        var grid = new char[size, size]; // '\0' = still empty
        if (ctx.Luck <= 0)
        {
            for (var row = 0; row < size; row++)
            {
                for (var col = 0; col < size; col++)
                    grid[row, col] = ctx.Bag.Draw(ctx.Rng);
            }

            return grid;
        }

        var templates = (int)Math.Round(0.6 * size * ctx.Luck);
        for (var i = 0; i < templates; i++)
        {
            var word = SampleSeedWord(size, ctx);
            if (word is null)
                break;

            if (TryLayWord(grid, word, ctx))
                NoteWordPlayed(word);
        }

        var neighbours = new char[8];
        for (var row = 0; row < size; row++)
        {
            for (var col = 0; col < size; col++)
            {
                if (grid[row, col] != '\0')
                    continue;

                CollectGridNeighbours(grid, row, col, neighbours);
                grid[row, col] = SampleContextLetter(neighbours, ctx);
            }
        }

        return grid;
    }

    private static void CollectGridNeighbours(char[,] grid, int row, int col, Span<char> neighbours)
    {
        var size = grid.GetLength(0);
        var offsets = NGramModel.NeighbourOffsets;
        for (var i = 0; i < offsets.Length; i++)
        {
            var (r, c) = (row + offsets[i].Row, col + offsets[i].Col);
            neighbours[i] = r >= 0 && r < size && c >= 0 && c < size && grid[r, c] != '\0' ? grid[r, c] : '\0';
        }
    }

    /// <summary>
    /// Samples a seed word: a length first (weights len^(0.5+2.5·luck) over the
    /// available buckets between the min word length and what a winding path on this
    /// board can host), then one of six uniform draws from that bucket, soft-max kept
    /// by popularity at the luck temperature.
    /// </summary>
    private string? SampleSeedWord(int size, DropContext ctx)
    {
        var minLen = Math.Max(ctx.MinWordLength, 3);
        var maxLen = Math.Min(ctx.EffectiveMaxWordLength, Math.Min(2 * size + 1, _wordsByLength.Length - 1));

        Span<double> lengthWeights = stackalloc double[Math.Max(0, maxLen - minLen + 1)];
        var buckets = 0;
        for (var len = minLen; len <= maxLen; len++)
        {
            var weight = _wordsByLength[len].Count == 0 ? 0 : Math.Pow(len, 0.5 + 2.5 * ctx.Luck);
            lengthWeights[len - minLen] = weight;
            buckets += weight > 0 ? 1 : 0;
        }

        if (buckets == 0)
            return null;

        var chosenLength = minLen + WeightedIndex(lengthWeights, ctx.Rng);
        var bucket = _wordsByLength[chosenLength];

        const int draws = 6;
        Span<int> picked = stackalloc int[draws];
        Span<double> weights = stackalloc double[draws];
        var spellable = 0;
        for (var i = 0; i < draws; i++)
        {
            var index = bucket[ctx.Rng.Next(bucket.Count)];
            picked[i] = index;
            // Only words the bag could have spelled: a restricted alphabet must not
            // grow letters the game can never draw.
            weights[i] = IsSpellable(_words[index], ctx.Bag) ? 1.0 / (1.0 + index / 2500.0) : 0.0;
            if (weights[i] > 0)
                spellable++;
        }

        if (spellable == 0)
            return null;

        return _words[picked[WeightedIndex(weights, ctx.Rng)]];
    }

    /// <summary>True when every letter of <paramref name="word"/> is drawable from the bag.</summary>
    private static bool IsSpellable(string word, LetterBag bag)
    {
        foreach (var ch in word)
        {
            if (!bag.Contains(char.ToUpperInvariant(ch)))
                return false;
        }

        return true;
    }

    /// <summary>Weighted index draw over a span of non-negative weights (sum > 0).</summary>
    private static int WeightedIndex(ReadOnlySpan<double> weights, IRandom rng)
    {
        var sum = 0.0;
        foreach (var weight in weights)
            sum += weight;

        var roll = rng.Next(RollScale) / (double)RollScale * sum;
        for (var i = 0; i < weights.Length; i++)
        {
            roll -= weights[i];
            if (roll <= 0 && weights[i] > 0)
                return i;
        }

        for (var i = 0; i < weights.Length; i++)
        {
            if (weights[i] > 0)
                return i;
        }

        return 0;
    }

    /// <summary>
    /// Lays <paramref name="word"/> (upper-case) onto empty/matching cells of the grid
    /// along one rule-legal path: random starts, a per-attempt shuffled direction
    /// order, DFS matching fixed letters and consuming empties, bend/diagonal rules
    /// honored. Bounded attempts — failure just skips this word (variety, not perfection).
    /// </summary>
    private bool TryLayWord(char[,] grid, string word, DropContext ctx)
    {
        word = word.ToUpperInvariant();
        var size = grid.GetLength(0);
        var directions = ctx.AllowDiagonals ? new int[8] { 0, 1, 2, 3, 4, 5, 6, 7 } : OrthogonalDirections.ToArray();

        for (var attempt = 0; attempt < 60; attempt++)
        {
            var startRow = ctx.Rng.Next(size);
            var startCol = ctx.Rng.Next(size);
            Shuffle(directions, ctx.Rng);

            var visited = new bool[size, size];
            var path = new List<(int Row, int Col)>(word.Length);
            if (Lay(grid, word, 0, startRow, startCol, dir: -1, bends: 0, directions, ctx.MaxBends, visited, path))
                return true;
        }

        return false;
    }

    /// <summary>DFS step of <see cref="TryLayWord"/>: cell must be empty or already carry word[depth].</summary>
    private static bool Lay(
        char[,] grid, string word, int depth, int row, int col, int dir, int bends,
        int[] directions, int? maxBends, bool[,] visited, List<(int Row, int Col)> path)
    {
        var size = grid.GetLength(0);
        if (row < 0 || row >= size || col < 0 || col >= size || visited[row, col])
            return false;

        var cell = grid[row, col];
        if (cell != '\0' && char.ToUpperInvariant(cell) != word[depth])
            return false;

        visited[row, col] = true;
        path.Add((row, col));

        if (depth + 1 == word.Length)
        {
            for (var i = 0; i < path.Count; i++)
            {
                var (r, c) = path[i];
                if (grid[r, c] == '\0')
                    grid[r, c] = word[i];
            }

            return true;
        }

        for (var t = 0; t < directions.Length; t++)
        {
            var d = directions[t];
            var stepBends = dir < 0 || d == dir ? bends : bends + 1;
            if (maxBends is int limit && stepBends > limit)
                continue;

            if (Lay(grid, word, depth + 1, row + DR[d], col + DC[d], d, stepBends, directions, maxBends, visited, path))
                return true;
        }

        path.RemoveAt(path.Count - 1);
        visited[row, col] = false;
        return false;
    }

    private static void Shuffle(int[] array, IRandom rng)
    {
        for (var i = array.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (array[i], array[j]) = (array[j], array[i]);
        }
    }

    // ---- bottom-row smart reroll ----------------------------------------------

    /// <summary>
    /// The redesigned aging mutation (docs/SMART-DROP.md §6): picks one bottom-row
    /// tile and a <em>different</em> letter for it such that the change creates the
    /// best word through that cell net of the words the old letter was participating
    /// in. Falls back to the best n-gram-context letter when no word is creatable
    /// through any bottom cell. Returns null only when the bottom row has no tiles.
    /// </summary>
    public (int Row, int Col, char Letter)? PlanBottomRowReroll(Board board, DropContext ctx)
    {
        ArgumentNullException.ThrowIfNull(board);
        Validate(ctx);

        var row = board.Size - 1;
        var minLen = Math.Max(ctx.MinWordLength, 3);
        var maxLen = Math.Min(ctx.EffectiveMaxWordLength, _trie.MaxDepth);
        var perSearchBudget = Math.Max(4_000, RerollSearchBudget / (2 * board.Size));

        var options = new List<(int Col, char Letter, double Score)>();
        var fallback = new List<(int Col, char Letter, double Score)>();

        for (var col = 0; col < board.Size; col++)
        {
            if (board[row, col] is not { } tile)
                continue;

            var current = tile.Letter;
            var allowed = AllowedLetters(ctx.Bag);

            // Words creatable through the cell (it is the single wildcard).
            var created = new Dictionary<char, double>();
            var createdSnapshot = Snapshot(board, new Dictionary<(int Row, int Col), char>(), unassignedAreWildcards: false);
            createdSnapshot[row, col] = '\0';
            var anchors = new bool[board.Size, board.Size];
            anchors[row, col] = true;

            var createdSearch = new BoardSearch(_trie, createdSnapshot, anchors, requireWildcard: true, allowed,
                ctx.AllowDiagonals, ctx.MaxBends, minLen, maxLen, perSearchBudget,
                DedupeMode.ByWordAndAnchorLetter, (row, col));
            createdSearch.Run();
            foreach (var candidate in createdSearch.Results)
            {
                var anchorIndex = candidate.Path.IndexOf((row, col));
                if (anchorIndex < 0)
                    continue;

                var letter = char.ToUpperInvariant(candidate.Word[anchorIndex]);
                var score = ScoreCandidate(candidate);
                if (letter != current && (!created.TryGetValue(letter, out var best) || score > best))
                    created[letter] = score;
            }

            // Words the current letter participates in (what the change would break).
            var brokenScore = 0.0;
            var brokenSnapshot = Snapshot(board, new Dictionary<(int Row, int Col), char>(), unassignedAreWildcards: false);
            var brokenSearch = new BoardSearch(_trie, brokenSnapshot, anchors, requireWildcard: false, allowed,
                ctx.AllowDiagonals, ctx.MaxBends, minLen, maxLen, perSearchBudget, DedupeMode.ByWord);
            brokenSearch.Run();
            foreach (var candidate in brokenSearch.Results)
                brokenScore += ScoreCandidate(candidate);

            foreach (var (letter, gain) in created)
                options.Add((col, letter, gain - 0.8 * brokenScore));

            // N-gram fallback for this cell: the best-fitting different letter.
            var neighbours = new char[8];
            CollectNeighbours(board, row, col, new Dictionary<(int Row, int Col), char>(), neighbours);
            var fallbackBest = ('\0', double.NegativeInfinity);
            for (var letter = 'A'; letter <= 'Z'; letter++)
            {
                if (letter == current || ctx.Bag.WeightOf(letter) == 0)
                    continue;

                var score = _ngrams.ContextScore(letter, neighbours) + 0.3 * Math.Log(ctx.Bag.ProbabilityOf(letter) + 1e-4);
                if (score > fallbackBest.Item2)
                    fallbackBest = (letter, score);
            }

            if (fallbackBest.Item1 != '\0')
                fallback.Add((col, fallbackBest.Item1, fallbackBest.Item2));
        }

        if (options.Count > 0)
        {
            options.Sort(static (a, b) => b.Score.CompareTo(a.Score));
            var width = Math.Min(SoftmaxWidth, options.Count);
            var temperature = Math.Max(0.01, 0.05 + 0.6 * (1.0 - ctx.Luck));
            var max = options[0].Score;

            Span<double> weights = width <= 128 ? stackalloc double[width] : new double[width];
            var sum = 0.0;
            for (var i = 0; i < width; i++)
            {
                weights[i] = Math.Exp((options[i].Score - max) / temperature);
                sum += weights[i];
            }

            var roll = ctx.Rng.Next(RollScale) / (double)RollScale * sum;
            for (var i = 0; i < width; i++)
            {
                roll -= weights[i];
                if (roll <= 0)
                    return (row, options[i].Col, options[i].Letter);
            }

            return (row, options[0].Col, options[0].Letter);
        }

        if (fallback.Count > 0)
        {
            fallback.Sort(static (a, b) => b.Score.CompareTo(a.Score));
            var pick = fallback[ctx.Rng.Next(Math.Min(3, fallback.Count))];
            return (row, pick.Col, pick.Letter);
        }

        return null;
    }

    private static void Validate(DropContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(ctx.Rng);
        ArgumentNullException.ThrowIfNull(ctx.Bag);
    }

    /// <summary>One word the search found placeable: the word, its path, and how many wildcard cells it consumes.</summary>
    private sealed record Candidate(string Word, List<(int Row, int Col)> Path, int WildcardsOnPath);

    /// <summary>
    /// How a search dedupes its candidates: wildcard-rich boards would otherwise flood
    /// the candidate budget with dozens of path-variants of the same word, crowding
    /// diverse words out of the soft-max window.
    /// </summary>
    private enum DedupeMode
    {
        /// <summary>Keep every path (the classic anchor search behavior).</summary>
        None,

        /// <summary>One path per word — the spawn search's choice mode.</summary>
        ByWord,

        /// <summary>One path per (word, letter at the anchor cell) — the reroll's created-search needs different letters to survive.</summary>
        ByWordAndAnchorLetter,
    }

    /// <summary>
    /// The wildcard word search (docs/SMART-DROP.md §5 step 3): a trie-pruned DFS over
    /// the letter snapshot in which '\0' cells branch over every child the trie still
    /// allows, while fixed cells consume their letter — enumerating every word that
    /// could be traced under the game's path rules once the wildcards take letters.
    /// Recording requires the path to cover an anchor cell and (optionally) a
    /// wildcard, so refills only count words the new letters actually build, and the
    /// reroll can count words through one specific cell. Bounded by a deterministic
    /// node budget; starts are ordered nearest-anchor-first so long-word candidates
    /// surface before the budget can run dry.
    /// </summary>
    private sealed class BoardSearch
    {
        private readonly Trie _trie;
        private readonly char[,] _letters;
        private readonly bool[,] _anchors;
        private readonly bool _requireWildcard;
        private readonly bool[] _allowedLetters; // bag membership — wildcards only take alphabet letters
        private readonly int[] _directions;
        private readonly int? _maxBends;
        private readonly int _size;
        private readonly int _minLength;
        private readonly int _maxLength;
        private readonly int _budget;
        private readonly DedupeMode _dedupe;
        private readonly HashSet<string> _dedupeSet = new(StringComparer.Ordinal);
        private readonly (int Row, int Col)? _dedupeAnchor;
        private readonly List<(int Row, int Col)> _path = new();
        private readonly List<Candidate> _results = new();
        private readonly bool[,] _visited;
        private int _visits;
        private bool _done;

        public BoardSearch(
            Trie trie, char[,] letters, bool[,] anchors, bool requireWildcard, bool[] allowedLetters,
            bool allowDiagonals, int? maxBends, int minLength, int maxLength,
            int budget, DedupeMode dedupe, (int Row, int Col)? dedupeAnchor = null)
        {
            _trie = trie;
            _letters = letters;
            _anchors = anchors;
            _requireWildcard = requireWildcard;
            _allowedLetters = allowedLetters;
            _directions = allowDiagonals ? new int[8] { 0, 1, 2, 3, 4, 5, 6, 7 } : OrthogonalDirections;
            _maxBends = maxBends;
            _size = letters.GetLength(0);
            _minLength = minLength;
            _maxLength = Math.Max(1, maxLength);
            _budget = budget;
            _dedupe = dedupe;
            _dedupeAnchor = dedupeAnchor;
            _visited = new bool[_size, _size];
        }

        public List<Candidate> Results => _results;

        public void Run()
        {
            if (_trie.Count == 0 || _minLength > _trie.MaxDepth)
                return;

            // Starts ordered by Chebyshev distance to the nearest anchor: cells that
            // can actually contribute a recorded word first, far corners skipped.
            var starts = new List<(int Distance, int Row, int Col)>();
            for (var row = 0; row < _size; row++)
            {
                for (var col = 0; col < _size; col++)
                {
                    var distance = int.MaxValue;
                    for (var anchorRow = 0; anchorRow < _size && distance > _maxLength; anchorRow++)
                    {
                        for (var anchorCol = 0; anchorCol < _size; anchorCol++)
                        {
                            if (!_anchors[anchorRow, anchorCol])
                                continue;

                            var chebyshev = Math.Max(Math.Abs(anchorRow - row), Math.Abs(anchorCol - col));
                            if (chebyshev < distance)
                                distance = chebyshev;
                        }
                    }

                    if (distance < _maxLength)
                        starts.Add((distance, row, col));
                }
            }

            starts.Sort(static (a, b) => a.Distance != b.Distance
                ? a.Distance.CompareTo(b.Distance)
                : a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Col.CompareTo(b.Col));

            foreach (var (_, row, col) in starts)
            {
                if (_done)
                    return;

                // The start cell joins path+visited before the first Step, so no path
                // may return to it (the same invariant every later cell gets from Push).
                Push(row, col);
                var letter = _letters[row, col];
                if (letter == '\0')
                {
                    // Wildcard start: every allowed trie child is an option.
                    var root = _trie.Root;
                    for (var i = 0; i < root.ChildCount; i++)
                    {
                        if (_done)
                            break;

                        if (_allowedLetters[root.Keys[i] - 'a'])
                            Step(row, col, root.Kids[i], depth: 1, dir: -1, bends: 0, wildcards: 1, anchorsHit: _anchors[row, col] ? 1 : 0);
                    }
                }
                else if (_trie.TryWalk(_trie.Root, letter, out var start))
                {
                    Step(row, col, start!, depth: 1, dir: -1, bends: 0, wildcards: 0, anchorsHit: _anchors[row, col] ? 1 : 0);
                }

                Pop();
            }
        }

        /// <summary>DFS step for the cell (row, col) — already on <see cref="_path"/> and marked visited.</summary>
        private void Step(int row, int col, TrieNode node, int depth, int dir, int bends, int wildcards, int anchorsHit)
        {
            if (_done)
                return;

            if (node.IsWord && depth >= _minLength && anchorsHit > 0 && (!_requireWildcard || wildcards > 0))
            {
                if (DedupeKeyAllows(node.Word!))
                    _results.Add(new Candidate(node.Word!, new List<(int Row, int Col)>(_path), wildcards));

                if (_results.Count >= MaxCandidates)
                {
                    _done = true;
                    return;
                }
            }

            if (depth >= _maxLength)
                return;

            foreach (var d in _directions)
            {
                if (_done)
                    return;

                var stepBends = dir < 0 || d == dir ? bends : bends + 1;
                if (_maxBends is int limit && stepBends > limit)
                    continue;

                var (nextRow, nextCol) = (row + DR[d], col + DC[d]);
                if (nextRow < 0 || nextRow >= _size || nextCol < 0 || nextCol >= _size || _visited[nextRow, nextCol])
                    continue;

                if (++_visits > _budget)
                {
                    _done = true;
                    return;
                }

                var letter = _letters[nextRow, nextCol];
                if (letter == '\0')
                {
                    // Wildcard cell: branch over every allowed child the trie permits here.
                    for (var i = 0; i < node.ChildCount; i++)
                    {
                        if (!_allowedLetters[node.Keys[i] - 'a'])
                            continue;

                        var child = node.Kids[i];
                        Push(nextRow, nextCol);
                        Step(nextRow, nextCol, child, depth + 1, d, stepBends, wildcards + 1, anchorsHit + (_anchors[nextRow, nextCol] ? 1 : 0));
                        Pop();
                        if (_done)
                            return;
                    }
                }
                else if (_trie.TryWalk(node, letter, out var next))
                {
                    Push(nextRow, nextCol);
                    Step(nextRow, nextCol, next!, depth + 1, d, stepBends, wildcards, anchorsHit + (_anchors[nextRow, nextCol] ? 1 : 0));
                    Pop();
                }
            }
        }

        /// <summary>
        /// The recording gate: ByWord keeps the first path per word, ByWordAndAnchorLetter
        /// the first per word+anchor-letter pair, None keeps everything. First-found wins,
        /// which in the distance-ordered start sweep means the most anchor-centric path.
        /// </summary>
        private bool DedupeKeyAllows(string word)
        {
            if (_dedupe == DedupeMode.None)
                return true;

            string key;
            if (_dedupe == DedupeMode.ByWord)
            {
                key = word;
            }
            else
            {
                var anchorIndex = _path.IndexOf(_dedupeAnchor!.Value);
                key = anchorIndex < 0 ? word : word + ':' + word[anchorIndex];
            }

            return _dedupeSet.Add(key);
        }

        private void Push(int row, int col)
        {
            _path.Add((row, col));
            _visited[row, col] = true;
        }

        private void Pop()
        {
            var (row, col) = _path[^1];
            _path.RemoveAt(_path.Count - 1);
            _visited[row, col] = false;
        }
    }
}
