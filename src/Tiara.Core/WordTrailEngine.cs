namespace Tiara.Core;

/// <summary>
/// Word-trail mode (branch <c>word-trail</c>, Step 25): no swapping — the player traces
/// a path of 8-adjacent tiles (mouse or touch drag) and the traced letters must spell a
/// dictionary word. Valid trails clear, tiles fall, fresh ones drop in, and the board
/// ages one mutation per cleared word. There are <b>no cascades</b>: words never
/// auto-clear, and words left lying on the board are simply part of the puzzle.
/// </summary>
/// <remarks>
/// Path rules (<see cref="TryWord"/>): cells in bounds and non-empty, no cell visited
/// twice, every step to an 8-neighbor (4-neighbor when <see cref="GameConfig.AllowDiagonals"/>
/// is false), length ≥ <see cref="GameConfig.MinWordLength"/>, the letter sequence a
/// terminal trie word, and the number of direction changes within
/// <see cref="GameConfig.MaxBends"/> (1 = the classic one-bend L, null = unlimited,
/// 0 = straight). The event log mirrors the swap engine's wave shape minus the cascade:
/// <see cref="WordApplied"/> → <see cref="TilesRemoved"/> → <see cref="TilesFell"/> →
/// <see cref="TilesSpawned"/> → <see cref="TileMutated"/> (optional) → <see cref="MoveFinished"/>.
/// Gravity/spawn/aging are this engine's own copies of the swap engine's transitions —
/// the two engines stay independent so the mainline game is untouched by this branch.
/// </remarks>
public sealed class WordTrailEngine
{
    private const int MutationRedraws = 16;

    private readonly BoardGenerator _generator = new();
    private readonly Trie _trie;
    private readonly SmartDropPlanner _planner;
    private readonly LetterBag _bag;

    /// <summary>
    /// Creates a trail engine and installs its first board, generated with the same
    /// solvability retry as the swap engine but against the trail solver: the first
    /// board already contains at least one traceable word. Luck &gt; 0 seeds the board
    /// through the smart-drop planner (template words + n-gram filler) before the
    /// solvability retry.
    /// </summary>
    public WordTrailEngine(GameConfig config, Trie trie, IRandom rng, Board? initialBoard = null)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        Config.Validate();
        _trie = trie ?? throw new ArgumentNullException(nameof(trie));
        Rng = rng ?? throw new ArgumentNullException(nameof(rng));
        _planner = new SmartDropPlanner(trie);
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

    /// <summary>The live board (row 0 = top); full whenever no move is in progress.</summary>
    public Board Board { get; private set; }

    /// <summary>The validated configuration this engine plays under.</summary>
    public GameConfig Config { get; }

    /// <summary>The random source for spawn letters, aging and (re)generation.</summary>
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

    /// <summary>Cumulative score (one point per cleared letter); reset by <see cref="Restart"/>.</summary>
    public int Score { get; private set; }

    /// <summary>Boards drawn by the last generation (constructor/Restart); 0 = injected board.</summary>
    public int GenerationAttemptsUsed { get; private set; }

    /// <summary>
    /// Submits a traced path. Valid → the trail clears (remove → fall → spawn → one
    /// aging mutation), score grows by the word's length, the log ends with a
    /// successful <see cref="MoveFinished"/>. Invalid (path rule broken or not a
    /// dictionary word) → a <see cref="WordRejected"/> event and a failed
    /// <see cref="MoveFinished"/>; the board is untouched.
    /// </summary>
    public IReadOnlyList<IEngineEvent> TryWord(IReadOnlyList<(int Row, int Col)> path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var events = new List<IEngineEvent>();
        var cells = path.Select(p => new TilePos(p.Row, p.Col)).ToList();

        if (TryReadWord(cells, out var word))
        {
            events.Add(new WordApplied(word!, cells));

            // Remove the traced tiles.
            var removed = new List<RemovedTile>(cells.Count);
            foreach (var cell in cells)
            {
                var tile = Board[cell.Row, cell.Col]!;
                removed.Add(new RemovedTile(tile.Id, word!, cell));
                Board[cell.Row, cell.Col] = null;
            }

            events.Add(new TilesRemoved(removed));
            events.Add(ApplyGravity());
            events.Add(SpawnTiles());

            var mutation = MutateTile();
            if (mutation is not null)
                events.Add(mutation);

            Score += word!.Length;
            _planner.NoteWordPlayed(word);
            events.Add(new MoveFinished(new MoveResult(Success: true, WordsFormed: 1, ComboDepth: 0, Score)));
        }
        else
        {
            var letters = new string(cells
                .Where(c => c.Row >= 0 && c.Row < Board.Size && c.Col >= 0 && c.Col < Board.Size)
                .Select(c => Board[c.Row, c.Col]?.Letter ?? '?')
                .ToArray());
            events.Add(new WordRejected(letters, cells));
            events.Add(new MoveFinished(new MoveResult(Success: false, WordsFormed: 0, ComboDepth: 0, Score)));
        }

        return events;
    }

    /// <summary>
    /// Re-deals the board's letters in place (multiset preserved, ids kept) — a rescue
    /// for the player, not a scoring move: no auto-clear runs afterwards (there is no
    /// cascade in this mode), so the fresh layout may legitimately contain dormant
    /// words. Returns a one-event log (just MoveFinished) for the UI's shared pipeline.
    /// </summary>
    public IReadOnlyList<IEngineEvent> Shuffle()
    {
        _generator.Shuffle(Board, Rng);
        return new[]
        {
            new MoveFinished(new MoveResult(Success: true, WordsFormed: 0, ComboDepth: 0, Score)),
        };
    }

    /// <summary>Fresh board (solvability-retried, <see cref="GenerationAttemptsUsed"/> updated), score 0.</summary>
    public void Restart()
    {
        Board = GenerateBoard(out var attempts);
        GenerationAttemptsUsed = attempts;
        Score = 0;
    }

    /// <summary>True when the current board contains at least one traceable word.</summary>
    public bool HasAnyWord() => FindAnyWord() is not null;

    /// <summary>
    /// The hint: the first traceable word found by a row-major Boggle-style DFS
    /// (trie-pruned, revisit-free, honoring <see cref="GameConfig.AllowDiagonals"/> and
    /// <see cref="GameConfig.MaxBends"/>), or null on a dead board. Deterministic for a
    /// given board; never mutates anything.
    /// </summary>
    public TrailWord? FindAnyWord()
    {
        var visited = new bool[Board.Size, Board.Size];
        var path = new List<TilePos>();
        var letters = new char[Board.Size * Board.Size];

        for (var row = 0; row < Board.Size; row++)
        {
            for (var col = 0; col < Board.Size; col++)
            {
                if (Board[row, col] is not { } tile || !_trie.TryWalk(_trie.Root, tile.Letter, out var start))
                    continue;

                visited[row, col] = true;
                path.Add(new TilePos(row, col));
                letters[0] = char.ToLowerInvariant(tile.Letter); // trie words are lower-case

                if (Solve(row, col, start!, 1, dirRow: null, dirCol: null, bends: 0, path, letters, visited)
                    is { } found)
                    return found;

                path.RemoveAt(path.Count - 1);
                visited[row, col] = false;
            }
        }

        return null;
    }

    /// <summary>A word the solver found: the word plus the cells that trace it, in trace order.</summary>
    public sealed record TrailWord(string Word, IReadOnlyList<TilePos> Path);

    /// <summary>
    /// DFS step of the solver: extends from (row, col) whose trie node is
    /// <paramref name="node"/>, carrying the current direction and bend count for the
    /// <see cref="GameConfig.MaxBends"/> limit. Terminal nodes at ≥ min length return
    /// the found word immediately (row-major order makes the result deterministic).
    /// </summary>
    private TrailWord? Solve(
        int row, int col, TrieNode node, int depth, int? dirRow, int? dirCol, int bends,
        List<TilePos> path, char[] letters, bool[,] visited)
    {
        if (node.IsWord && depth >= Config.MinWordLength)
            return new TrailWord(new string(letters, 0, depth), path.ToList());

        if (depth >= _trie.MaxDepth)
            return null;

        for (var dr = -1; dr <= 1; dr++)
        {
            for (var dc = -1; dc <= 1; dc++)
            {
                if (dr == 0 && dc == 0)
                    continue;

                if (!Config.AllowDiagonals && dr != 0 && dc != 0)
                    continue;

                var (r, c) = (row + dr, col + dc);
                if (r < 0 || r >= Board.Size || c < 0 || c >= Board.Size || visited[r, c])
                    continue;

                if (Board[r, c] is not { } tile || !_trie.TryWalk(node, tile.Letter, out var next))
                    continue; // dead prefix — prune the branch

                var stepBends = dirRow is null || dirRow == dr && dirCol == dc ? bends : bends + 1;
                if (Config.MaxBends is int maxBends && stepBends > maxBends)
                    continue;

                visited[r, c] = true;
                path.Add(new TilePos(r, c));
                letters[depth] = char.ToLowerInvariant(tile.Letter); // trie words are lower-case

                if (Solve(r, c, next!, depth + 1, dr, dc, stepBends, path, letters, visited) is { } found)
                    return found;

                path.RemoveAt(path.Count - 1);
                visited[r, c] = false;
            }
        }

        return null;
    }

    /// <summary>
    /// Validates the traced cells against every path rule and, on success, outputs the
    /// dictionary word they spell. Pure check — the board is not touched.
    /// </summary>
    private bool TryReadWord(IReadOnlyList<TilePos> cells, out string? word)
    {
        word = null;

        if (cells.Count < Config.MinWordLength || cells.Count > _trie.MaxDepth)
            return false;

        // Distinct cells, in-bounds, non-empty; letters walked through the trie.
        var seen = new HashSet<TilePos>();
        var node = _trie.Root;
        var bends = 0;
        (int Dr, int Dc)? direction = null;

        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            if (cell.Row < 0 || cell.Row >= Board.Size || cell.Col < 0 || cell.Col >= Board.Size)
                return false;
            if (!seen.Add(cell))
                return false;
            if (Board[cell.Row, cell.Col] is not { } tile)
                return false;
            if (!_trie.TryWalk(node, tile.Letter, out var next))
                return false; // not even a prefix — no word can match

            node = next!;

            if (i > 0)
            {
                var (dr, dc) = (cell.Row - cells[i - 1].Row, cell.Col - cells[i - 1].Col);
                var chebyshev = Math.Max(Math.Abs(dr), Math.Abs(dc));
                if (chebyshev != 1)
                    return false; // not adjacent (or same cell, caught above)
                if (!Config.AllowDiagonals && dr != 0 && dc != 0)
                    return false;

                if (direction is { } dir && (dir.Dr != dr || dir.Dc != dc))
                    bends++;
                direction = (dr, dc);

                if (Config.MaxBends is int maxBends && bends > maxBends)
                    return false;
            }
        }

        if (!node.IsWord)
            return false;

        word = node.Word;
        return true;
    }

    /// <summary>Per-column gravity, bottom-compacting; a copy of the swap engine's transition.</summary>
    private TilesFell ApplyGravity()
    {
        var moves = new List<FallMove>();

        for (var col = 0; col < Board.Size; col++)
        {
            var writeRow = Board.Size - 1;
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
    /// Fills each column's top gaps with fresh letters; ids from <see cref="Board.NextTileId"/>.
    /// Luck 0 keeps the legacy weighted roll (identical rng consumption); luck &gt; 0
    /// asks the smart-drop planner for every hole's letter (templates + n-gram filler,
    /// docs/SMART-DROP.md) and installs its plan in the same column-major order.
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

        var ctx = new DropContext(Rng, Luck, Config.MinWordLength, Config.AllowDiagonals, Config.MaxBends, _bag);
        foreach (var planned in _planner.PlanSpawn(Board, ctx))
        {
            var tile = new Tile(Board.NextTileId++, planned.Letter);
            Board[planned.Row, planned.Col] = tile;
            spawned.Add(new SpawnedTile(tile.Id, tile.Letter, Row: planned.Row, Col: planned.Col));
        }

        return new TilesSpawned(spawned);
    }

    /// <summary>
    /// One aging mutation per cleared word, dispatched by the live
    /// <see cref="MutationMode"/> (Step 26): none → no event; random → the classic
    /// Step-18 rule (a random tile of a random over-frequent letter takes a random
    /// letter); smartBottomRow → one bottom-row tile rerolls to a letter chosen to
    /// create good words (net of what the change breaks). All draws come from
    /// <see cref="Rng"/>, so a seeded game ages deterministically.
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
        var ctx = new DropContext(Rng, Luck, Config.MinWordLength, Config.AllowDiagonals, Config.MaxBends, _bag);
        if (_planner.PlanBottomRowReroll(Board, ctx) is not { } reroll)
            return null;

        var agedTile = Board[reroll.Row, reroll.Col]!;
        var mutated = new Tile(agedTile.Id, reroll.Letter);
        Board[reroll.Row, reroll.Col] = mutated;
        return new TileMutated(mutated.Id, agedTile.Letter, reroll.Letter, new TilePos(reroll.Row, reroll.Col));
    }

    /// <summary>The classic Step-18 random aging — the mutation the game shipped before smart drop.</summary>
    private TileMutated? RandomAgingMutation()
    {
        var carriersByLetter = new Dictionary<char, List<(int Row, int Col)>>();
        foreach (var (row, col, tile) in Board.Cells)
        {
            if (!carriersByLetter.TryGetValue(tile.Letter, out var carriers))
                carriersByLetter[tile.Letter] = carriers = new List<(int Row, int Col)>();
            carriers.Add((row, col));
        }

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

        var mutated = new Tile(agedTile.Id, newLetter);
        Board[mutRow, mutCol] = mutated;
        return new TileMutated(mutated.Id, agedTile.Letter, newLetter, new TilePos(mutRow, mutCol));
    }

    /// <summary>
    /// Generates boards until one has a traceable word (bounded by
    /// <see cref="GameConfig.SpawnAttempts"/>). Luck &gt; 0 draws each candidate from
    /// the smart-drop seeded generator (template words + n-gram filler), which makes
    /// the first attempt almost always solvable — and interesting.
    /// </summary>
    private Board GenerateBoard(out int attemptsUsed)
    {
        var attempts = Math.Max(1, Config.SpawnAttempts);
        var board = NewBoard();
        attemptsUsed = 1;

        while (attemptsUsed < attempts && !HasAnyWord(board))
        {
            board = NewBoard();
            attemptsUsed++;
        }

        return board;
    }

    private Board NewBoard() =>
        Luck <= 0
            ? _generator.Generate(Config, Rng)
            : _generator.GenerateSeeded(Config, Rng, _planner, Luck, Config.AllowDiagonals, Config.MaxBends);

    /// <summary>Board-parameterized solver check for candidate boards not yet installed.</summary>
    private bool HasAnyWord(Board board)
    {
        var installed = Board;
        Board = board;
        try
        {
            return FindAnyWord() is not null;
        }
        finally
        {
            Board = installed;
        }
    }
}
