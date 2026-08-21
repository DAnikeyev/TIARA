namespace Tiara.Core;

/// <summary>
/// Drives the full move pipeline: swap → find words through the swapped cells →
/// remove → gravity → spawn → re-find through every cell that moved or spawned,
/// repeating while new words appear (combo waves) — but never endlessly: after
/// <see cref="GameConfig.MaxComboWaves"/> combo waves (waves beyond the first)
/// the cascade stops and the board keeps whatever the last wave produced.
/// Every wave also <em>ages</em> the board (Step 18): one tile whose letter occurs
/// more than twice changes to a different letter (<see cref="TileMutated"/>), and
/// its cell joins the next wave's anchors. Each move returns its ordered event log
/// for the UI to animate; the engine itself never waits on animations.
/// </summary>
/// <remarks>
/// <para>
/// Two gameplay toggles (Step 23) shape the pipeline.
/// <see cref="GameConfig.AllowCombos"/> false = strictly single-wave moves: only
/// the swap-anchored wave-0 search resolves a move (the shuffle's auto-clear runs
/// its first wave only too); the board is never re-scanned after falls/spawns, so
/// words left lying on it stay dormant until a future swap's anchored search
/// happens to pass through one of their cells — while <see cref="GameConfig.MaxComboWaves"/>
/// is simply inert. The wave-0 aging mutation still applies.
/// <see cref="GameConfig.AllowBentPaths"/> false threads straight-lines-only
/// through every finder call site (cascade, shuffle, <see cref="HasAnyValidSwap"/>,
/// <see cref="FindAnyValidSwap"/>), so hints and dead-board detection agree with
/// the scoring rules.
/// </para>
/// <para>
/// Board-generation retry lives here, not in <see cref="BoardGenerator"/>: the
/// generator stays a pure (cfg, rng) → board function with no dictionary
/// dependency, while the engine — which already owns the finder and config —
/// regenerates up to <see cref="GameConfig.SpawnAttempts"/> boards until one has a
/// valid swap, keeping the last attempt on exhaustion
/// (see <see cref="GenerationAttemptsUsed"/>).
/// </para>
/// </remarks>
public sealed class GameEngine
{
    private readonly BoardGenerator _generator = new();
    private readonly SmartDropPlanner _planner;
    private readonly LetterBag _bag;

    /// <summary>
    /// Creates an engine and installs its first board. With <paramref name="initialBoard"/>
    /// null the board is generated using the retry loop described on the class; an
    /// injected board (tests, future save/restore) is used as-is, skipping generation
    /// (recorded as <see cref="GenerationAttemptsUsed"/> = 0), and must have the
    /// configured <see cref="GameConfig.BoardSize"/>.
    /// </summary>
    public GameEngine(GameConfig config, WordFinder finder, IRandom rng, Board? initialBoard = null)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        Config.Validate();
        Finder = finder ?? throw new ArgumentNullException(nameof(finder));
        Rng = rng ?? throw new ArgumentNullException(nameof(rng));
        _planner = new SmartDropPlanner(finder.Trie);
        _bag = new LetterBag(config.Letters);
        Luck = Math.Clamp(config.Luck, 0, 1);
        MutationMode = config.MutationMode;

        if (initialBoard is null)
        {
            Board = GenerateBoard(out var attempts);
            GenerationAttemptsUsed = attempts;
        }
        else
        {
            if (initialBoard.Size != Config.BoardSize)
                throw new ArgumentException(
                    $"The injected board is {initialBoard.Size}×{initialBoard.Size}, " +
                    $"but the config requires BoardSize {Config.BoardSize}.",
                    nameof(initialBoard));

            Board = initialBoard;
            GenerationAttemptsUsed = 0;
        }
    }

    /// <summary>The live board (row 0 = top row); full whenever no move is in progress.</summary>
    public Board Board { get; private set; }

    /// <summary>The validated configuration this engine plays under.</summary>
    public GameConfig Config { get; }

    /// <summary>The word finder (trie + anchor-restricted search) used to score moves.</summary>
    public WordFinder Finder { get; }

    /// <summary>The random source for spawn letters and board (re)generation; keep it seeded for reproducible games.</summary>
    public IRandom Rng { get; }

    /// <summary>
    /// The live smart-drop luck (Step 26), seeded from <see cref="GameConfig.Luck"/> and
    /// freely adjustable mid-game (the UI slider writes it between moves; no restart,
    /// no recomposition). 0 = honest bag random (the engine's legacy spawn path,
    /// bit-identical for a seed), 1 = maximal bias towards long findable words.
    /// </summary>
    public double Luck { get; set; }

    /// <summary>
    /// The live aging-mutation rule (Step 26), seeded from
    /// <see cref="GameConfig.MutationMode"/>: none / classic random / smart bottom-row
    /// reroll. Independent of <see cref="Luck"/> — the two biases stack.
    /// </summary>
    public MutationMode MutationMode { get; set; }

    /// <summary>Cumulative score over all moves and shuffle auto-clears; reset by <see cref="Restart"/>.</summary>
    public int Score { get; private set; }

    /// <summary>
    /// How many boards the last generation (constructor or <see cref="Restart"/> with no
    /// injected board) drew. 1 means the first board already had a valid swap;
    /// a value equal to <see cref="GameConfig.SpawnAttempts"/> means the retry budget was
    /// exhausted and the installed board may have no valid swap at all — the UI can show
    /// a hint from this. 0 when the board was injected instead of generated.
    /// </summary>
    public int GenerationAttemptsUsed { get; private set; }

    /// <summary>
    /// Plays one move. Returns the ordered event log:
    /// <see cref="SwapApplied"/>; then, when a word formed, per wave
    /// <see cref="WaveStarted"/> → <see cref="TilesRemoved"/> → <see cref="TilesFell"/> →
    /// <see cref="TilesSpawned"/> (→ <see cref="TileMutated"/> when a letter aged the
    /// board that wave) repeated while new words appear; finally
    /// <see cref="MoveFinished"/>. When the swap forms no word the log is
    /// SwapApplied, SwapReverted, MoveFinished(success: false) and the board is
    /// exactly as before.
    /// </summary>
    /// <exception cref="InvalidOperationException">the swap is not a legal move
    /// (not orthogonally adjacent, out of bounds or over an empty cell) — the board
    /// is unchanged in that case and no events are produced.</exception>
    public IReadOnlyList<IEngineEvent> TrySwap((int Row, int Col) a, (int Row, int Col) b)
    {
        if (!Board.CanSwap(a, b))
            throw new InvalidOperationException(
                $"Cannot swap ({a.Row},{a.Col}) with ({b.Row},{b.Col}) on the {Board.Size}×{Board.Size} board.");

        var events = new List<IEngineEvent>();
        var posA = new TilePos(a.Row, a.Col);
        var posB = new TilePos(b.Row, b.Col);

        Board.Swap(a, b);
        events.Add(new SwapApplied(posA, posB));

        // The cascade loop searches through the two swapped cells first — a new word
        // cannot exist anywhere else, since nothing else changed.
        var (wordsFormed, comboDepth) = RunCascade(events, new[] { a, b });

        if (wordsFormed == 0)
        {
            Board.RevertSwap(a, b);
            events.Add(new SwapReverted(posA, posB));
            events.Add(new MoveFinished(new MoveResult(Success: false, WordsFormed: 0, ComboDepth: 0, Score: Score)));
        }
        else
        {
            events.Add(new MoveFinished(
                new MoveResult(Success: true, WordsFormed: wordsFormed, ComboDepth: comboDepth, Score: Score)));
        }

        return events;
    }

    /// <summary>
    /// Reassigns the board's letters randomly (letter multiset preserved) and then
    /// runs the cascade loop from scratch — anchored at every cell — so any word the
    /// shuffle accidentally laid down is cleared immediately, with its combos
    /// counting into <see cref="Score"/>. Returns the cascade's event log; it ends
    /// with <see cref="MoveFinished"/> whose Success is always true (the shuffle
    /// itself cannot fail; WordsFormed counts the auto-cleared words, possibly 0).
    /// </summary>
    public IReadOnlyList<IEngineEvent> Shuffle()
    {
        var events = new List<IEngineEvent>();
        _generator.Shuffle(Board, Rng);

        // Every cell may have changed letters, so every cell is an anchor.
        var allCells = new List<(int Row, int Col)>(Board.Size * Board.Size);
        for (var row = 0; row < Board.Size; row++)
        {
            for (var col = 0; col < Board.Size; col++)
                allCells.Add((row, col));
        }

        var (wordsFormed, comboDepth) = RunCascade(events, allCells);
        events.Add(new MoveFinished(
            new MoveResult(Success: true, WordsFormed: wordsFormed, ComboDepth: comboDepth, Score: Score)));
        return events;
    }

    /// <summary>
    /// Starts over: a freshly generated board (with the same valid-swap retry as the
    /// constructor, updating <see cref="GenerationAttemptsUsed"/>) and the score
    /// back to 0. Draws continue on the engine's <see cref="Rng"/>, so a seeded game
    /// stays reproducible.
    /// </summary>
    public void Restart()
    {
        Board = GenerateBoard(out var attempts);
        GenerationAttemptsUsed = attempts;
        Score = 0;
    }

    /// <summary>
    /// True when at least one legal swap on the current board forms a word (the UI
    /// can use this to detect a dead board). Brute-forces every orthogonally
    /// adjacent pair with the finder — cheap at N=8 (112 pairs) thanks to trie
    /// pruning. The board is left untouched.
    /// </summary>
    public bool HasAnyValidSwap() => HasAnyValidSwap(Board);

    /// <summary>
    /// The first adjacent pair whose swap forms a word — the Hint command's answer.
    /// Scans in the same deterministic order as <see cref="HasAnyValidSwap(Board)"/>
    /// (row-major; at each cell the right neighbor is tried before the down
    /// neighbor), so the answer is stable for a given board; returns null when the
    /// board is dead. Like <see cref="HasAnyValidSwap"/> this never mutates the
    /// board — each candidate swap happens (and is reverted) inside
    /// <see cref="WouldCreateWord"/>.
    /// </summary>
    public ((int Row, int Col) A, (int Row, int Col) B)? FindAnyValidSwap()
    {
        for (var row = 0; row < Board.Size; row++)
        {
            for (var col = 0; col < Board.Size; col++)
            {
                if (col + 1 < Board.Size && WouldCreateWord(Board, (row, col), (row, col + 1)))
                    return ((row, col), (row, col + 1));

                if (row + 1 < Board.Size && WouldCreateWord(Board, (row, col), (row + 1, col)))
                    return ((row, col), (row + 1, col));
            }
        }

        return null;
    }

    /// <summary>
    /// The cascade loop shared by <see cref="TrySwap"/> and <see cref="Shuffle"/>:
    /// find words through <paramref name="anchors"/>; while any are found, remove
    /// their tiles, apply gravity, spawn into the top gaps, age the board (one
    /// over-frequent letter's tile takes a new letter — <see cref="MutateTile"/>)
    /// and re-anchor at every cell that moved, spawned or mutated this wave. Wave
    /// scoring: each wave adds the sum of its word lengths multiplied by
    /// (1 + wave index), so combos pay double, triple…
    /// The loop is capped: once <see cref="GameConfig.MaxComboWaves"/> combo waves
    /// (waves beyond the first) have played, no new wave starts — a pathological
    /// board can never cascade forever, and the final board is simply whatever the
    /// last completed wave produced. With <see cref="GameConfig.AllowCombos"/>
    /// false (Step 23) the loop instead ends right after the first wave — the
    /// aging mutation still runs, but nothing re-anchors, so later waves never
    /// start and words the wave left on the board stay dormant.
    /// Returns (total words formed, combo depth = waves beyond the first, at most
    /// <see cref="GameConfig.MaxComboWaves"/>; always 0 with combos off).
    /// </summary>
    private (int WordsFormed, int ComboDepth) RunCascade(
        List<IEngineEvent> events, IReadOnlyList<(int Row, int Col)> anchors)
    {
        var wave = 0;
        var wordsFormed = 0;
        var currentAnchors = anchors;

        while (true)
        {
            // Combo cap (Step 17): wave indices 1..MaxComboWaves are the combo waves,
            // so once wave exceeds the cap no new wave starts — the cascade ends here.
            if (wave > Config.MaxComboWaves)
                break;

            var words = Finder.FindWords(Board, currentAnchors, Config.MinWordLength, Config.AllowBentPaths, Config.AllowDiagonals);
            if (words.Count == 0)
                break;

            wordsFormed += words.Count;
            events.Add(new WaveStarted(wave));
            Score += words.Sum(w => w.Word.Length) * (1 + wave);
            foreach (var found in words)
                _planner.NoteWordPlayed(found.Word);

            events.Add(RemoveWords(words));
            var fell = ApplyGravity();
            events.Add(fell);
            var spawned = SpawnTiles();
            events.Add(spawned);

            // Only cells that just changed can host a new word.
            var nextAnchors = new List<(int Row, int Col)>(fell.Moves.Count + spawned.Tiles.Count + 1);
            nextAnchors.AddRange(fell.Moves.Select(m => (m.ToRow, m.Col)));
            nextAnchors.AddRange(spawned.Tiles.Select(s => (s.Row, s.Col)));

            // Step 18: every wave ages the board — one tile of an over-frequent
            // letter takes a new letter, and its cell joins the next wave's anchors
            // (the changed letter can assemble words nothing else could).
            if (MutateTile() is { } mutation)
            {
                events.Add(mutation);
                nextAnchors.Add((mutation.Pos.Row, mutation.Pos.Col));
            }

            // Combos off (Step 23): the move resolved strictly in wave 0 — remove,
            // fall, spawn and the one aging mutation above, then the cascade ends.
            // Words the wave left lying on the board (pre-existing or accidentally
            // formed by the falls/spawns) stay dormant: no re-anchoring ever
            // re-scans them; a dormant word clears only when a future move's
            // swap-anchored search happens to pass through one of its cells.
            // MaxComboWaves is simply inert in this mode.
            currentAnchors = nextAnchors;

            wave++;

            if (!Config.AllowCombos)
                break;
        }

        return (wordsFormed, wave - 1);
    }

    /// <summary>
    /// Nulls every cell of every found word (overlapping words union: each cell is
    /// removed once, credited to the first word that covers it) and returns the
    /// removal event, tiles in word-discovery order.
    /// </summary>
    private TilesRemoved RemoveWords(IReadOnlyList<FoundWord> words)
    {
        var removed = new List<RemovedTile>();
        var seen = new HashSet<(int Row, int Col)>();

        foreach (var word in words)
        {
            foreach (var (row, col) in word.Path)
            {
                if (!seen.Add((row, col)))
                    continue;

                // The finder only walks non-empty cells, so the tile is there.
                var tile = Board[row, col]!;
                removed.Add(new RemovedTile(tile.Id, word.Word, new TilePos(row, col)));
            }
        }

        foreach (var tile in removed)
            Board[tile.Pos.Row, tile.Pos.Col] = null;

        return new TilesRemoved(removed);
    }

    /// <summary>
    /// Gravity: per column, non-null tiles compact downward preserving their order;
    /// the emptied cells form a null prefix at the top for <see cref="SpawnTiles"/>.
    /// Returns one <see cref="FallMove"/> per tile that actually changed rows.
    /// </summary>
    private TilesFell ApplyGravity()
    {
        var moves = new List<FallMove>();

        for (var col = 0; col < Board.Size; col++)
        {
            var writeRow = Board.Size - 1; // bottom-most free destination
            for (var row = Board.Size - 1; row >= 0; row--)
            {
                if (Board[row, col] is not { } tile)
                    continue;

                if (row != writeRow)
                {
                    Board[writeRow, col] = tile;
                    Board[row, col] = null;
                    moves.Add(new FallMove(tile.Id, FromRow: row, ToRow: writeRow, Col: col));
                }

                writeRow--;
            }
        }

        return new TilesFell(moves);
    }

    /// <summary>
    /// Fills each column's top gaps with fresh tiles (ids from <see cref="Board.NextTileId"/>,
    /// column 0 → N-1, top → bottom). Luck 0 keeps the legacy weighted roll (identical
    /// rng consumption); luck &gt; 0 asks the smart-drop planner for every hole's letter
    /// (templates + n-gram filler, docs/SMART-DROP.md) and installs its plan in the
    /// same column-major order. Must run after <see cref="ApplyGravity"/>.
    /// </summary>
    private TilesSpawned SpawnTiles()
    {
        var spawned = new List<SpawnedTile>();
        var letters = Config.Letters;

        if (Luck <= 0)
        {
            for (var col = 0; col < Board.Size; col++)
            {
                for (var row = 0; row < Board.Size && Board[row, col] is null; row++)
                {
                    var tile = new Tile(Board.NextTileId++, letters[Rng.Next(letters.Length)]);
                    Board[row, col] = tile;
                    spawned.Add(new SpawnedTile(tile.Id, tile.Letter, Row: row, Col: col));
                }
            }

            return new TilesSpawned(spawned);
        }

        // The swap mode's path rules: 1-bend L paths when AllowBentPaths, straight only
        // otherwise (MaxBends itself is the trail mode's knob and is inert here).
        var ctx = new DropContext(
            Rng, Luck, Config.MinWordLength, Config.AllowDiagonals,
            Config.AllowBentPaths ? 1 : 0, _bag);
        foreach (var planned in _planner.PlanSpawn(Board, ctx))
        {
            var tile = new Tile(Board.NextTileId++, planned.Letter);
            Board[planned.Row, planned.Col] = tile;
            spawned.Add(new SpawnedTile(tile.Id, tile.Letter, Row: planned.Row, Col: planned.Col));
        }

        return new TilesSpawned(spawned);
    }

    /// <summary>
    /// Redraw cap for the random aging mutation's new letter: a fair source needs a
    /// handful of draws to leave the old letter behind, while the cap plus the
    /// deterministic fallback below keep a scripted or degenerate <see cref="IRandom"/>
    /// (one that keeps answering with the old letter) from spinning forever.
    /// </summary>
    private const int MutationRedraws = 16;

    /// <summary>
    /// The wave's aging mutation, dispatched by the live <see cref="MutationMode"/>
    /// (Step 26): none → no event; random → the classic Step-18 rule (one tile of a
    /// random over-frequent letter takes a random letter); smartBottomRow → one
    /// bottom-row tile rerolls to a letter chosen to create good words. See
    /// <see cref="RandomAgingMutation"/> for the classic rule's details.
    /// </summary>
    private TileMutated? MutateTile() => MutationMode switch
    {
        MutationMode.None => null,
        MutationMode.SmartBottomRow => SmartRerollBottomRow(),
        _ => RandomAgingMutation(),
    };

    /// <summary>
    /// The smart bottom-row reroll: asks the planner for (cell, letter), then
    /// re-letters that tile in place — same id, same cell, exactly like the classic
    /// mutation, so the UI reuses the same event and animation.
    /// </summary>
    private TileMutated? SmartRerollBottomRow()
    {
        var ctx = new DropContext(
            Rng, Luck, Config.MinWordLength, Config.AllowDiagonals,
            Config.AllowBentPaths ? 1 : 0, _bag);
        if (_planner.PlanBottomRowReroll(Board, ctx) is not { } reroll)
            return null;

        var agedTile = Board[reroll.Row, reroll.Col]!;
        var mutated = new Tile(agedTile.Id, reroll.Letter);
        Board[reroll.Row, reroll.Col] = mutated;
        return new TileMutated(mutated.Id, agedTile.Letter, reroll.Letter, new TilePos(reroll.Row, reroll.Col));
    }

    /// <summary>
    /// Step 18's classic board aging, run after every wave's spawn: one letter occurring
    /// more than twice on the board is picked at random, then one of its tiles, and
    /// that tile changes to a different random letter of
    /// <see cref="GameConfig.Letters"/> — keeping its id and cell, exactly like a
    /// shuffle's in-place re-lettering. Returns the event, or null when no letter
    /// qualifies or the alphabet offers no different letter (a single-letter
    /// alphabet never mutates) — either way the move simply continues. All draws
    /// come from the engine's <see cref="Rng"/>, so a seeded game ages deterministically.
    /// </summary>
    private TileMutated? RandomAgingMutation()
    {
        // Letter occurrences, each letter's tiles collected in row-major order.
        var carriersByLetter = new Dictionary<char, List<(int Row, int Col)>>();
        foreach (var (row, col, tile) in Board.Cells)
        {
            if (!carriersByLetter.TryGetValue(tile.Letter, out var carriers))
                carriersByLetter[tile.Letter] = carriers = new List<(int Row, int Col)>();
            carriers.Add((row, col));
        }

        // Eligible letters (count > 2) in row-major first-seen order — a stable
        // list to draw from, so the same seed always ages the same way.
        var eligible = new List<List<(int Row, int Col)>>();
        var seen = new HashSet<char>();
        foreach (var (_, _, cell) in Board.Cells)
        {
            if (!seen.Add(cell.Letter))
                continue;

            var carriers = carriersByLetter[cell.Letter];
            if (carriers.Count > 2)
                eligible.Add(carriers);
        }

        if (eligible.Count == 0)
            return null;

        var chosen = eligible[Rng.Next(eligible.Count)];
        var (mutRow, mutCol) = chosen[Rng.Next(chosen.Count)];
        var agedTile = Board[mutRow, mutCol]!;
        var letters = Config.Letters;

        // An alphabet with no letter but the old one (a single-letter alphabet, or
        // one holding only the tile's letter) cannot age anything — no event.
        var hasOtherLetter = false;
        foreach (var letter in letters)
        {
            if (letter != agedTile.Letter)
            {
                hasOtherLetter = true;
                break;
            }
        }

        if (!hasOtherLetter)
            return null;

        // A different random letter: redraw while equal (the alphabet is weighted),
        // bounded, with a first-different-letter fallback that guarantees progress.
        char newLetter = agedTile.Letter;
        for (var attempt = 0; attempt < MutationRedraws && newLetter == agedTile.Letter; attempt++)
            newLetter = letters[Rng.Next(letters.Length)];
        if (newLetter == agedTile.Letter)
        {
            foreach (var letter in letters)
            {
                if (letter != agedTile.Letter)
                {
                    newLetter = letter;
                    break;
                }
            }
        }

        // Same id in the same cell — the UI re-letters the existing visual.
        var mutated = new Tile(agedTile.Id, newLetter);
        Board[mutRow, mutCol] = mutated;
        return new TileMutated(mutated.Id, agedTile.Letter, newLetter, new TilePos(mutRow, mutCol));
    }

    /// <summary>
    /// Generates boards until one has a valid swap, at most
    /// <see cref="GameConfig.SpawnAttempts"/> attempts (always at least one, even for
    /// a budget of 0 or less — the engine needs a board). Luck &gt; 0 draws each
    /// candidate from the smart-drop seeded generator, so the first board is biased
    /// towards findable words too. Reports the number of attempts used; on exhaustion
    /// the last board is returned as-is.
    /// </summary>
    private Board GenerateBoard(out int attemptsUsed)
    {
        var attempts = Math.Max(1, Config.SpawnAttempts);
        var board = NewBoard();
        attemptsUsed = 1;

        while (attemptsUsed < attempts && !HasAnyValidSwap(board))
        {
            board = NewBoard();
            attemptsUsed++;
        }

        return board;
    }

    private Board NewBoard() =>
        Luck <= 0
            ? _generator.Generate(Config, Rng)
            : _generator.GenerateSeeded(
                Config, Rng, _planner, Luck, Config.AllowDiagonals, Config.AllowBentPaths ? 1 : 0);

    /// <summary>Board-parameterized form of <see cref="HasAnyValidSwap"/>, usable on candidates not yet installed.</summary>
    private bool HasAnyValidSwap(Board board)
    {
        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
            {
                if (col + 1 < board.Size && WouldCreateWord(board, (row, col), (row, col + 1)))
                    return true;

                if (row + 1 < board.Size && WouldCreateWord(board, (row, col), (row + 1, col)))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Swaps, searches through both cells, swaps back; the board is restored even if the search throws.</summary>
    private bool WouldCreateWord(Board board, (int Row, int Col) a, (int Row, int Col) b)
    {
        if (!board.CanSwap(a, b))
            return false;

        board.Swap(a, b);
        try
        {
            return Finder.FindWords(board, new[] { a, b }, Config.MinWordLength, Config.AllowBentPaths, Config.AllowDiagonals).Count > 0;
        }
        finally
        {
            board.RevertSwap(a, b);
        }
    }
}
