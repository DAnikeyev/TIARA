using System.Diagnostics;
using Tiara.Core;

namespace Tiara.Tests;

public class GameEngineTests
{
    // ---- helpers ----------------------------------------------------------

    /// <summary>Builds a square board of upper-case letters; tile ids follow row-major order.</summary>
    private static Board FromRows(params string[] rows)
    {
        var board = new Board(rows.Length);
        var id = 0;
        for (var row = 0; row < rows.Length; row++)
        {
            Assert.Equal(rows.Length, rows[row].Length);
            for (var col = 0; col < rows[row].Length; col++)
                board[row, col] = new Tile(id++, rows[row][col]);
        }

        board.NextTileId = id;
        return board;
    }

    private static WordFinder Finder(params string[] words) => new(Trie.Build(words));

    // Luck 0 + classic random mutation: these tests script the legacy spawn/mutation
    // mechanics (Step 26 made smart drop + smart reroll the defaults instead).
    private static GameConfig Config(string letters, int spawnAttempts = 60) =>
        GameConfig.Default with
        {
            BoardSize = 5,
            Letters = letters,
            MinWordLength = 5,
            SpawnAttempts = spawnAttempts,
            Luck = 0,
            MutationMode = MutationMode.Random,
        };

    /// <summary>
    /// Deterministic IRandom: yields the given values in order, then repeats the
    /// last value forever. Lets tests script exactly which spawn letters appear.
    /// </summary>
    private sealed class SequenceRandom(params int[] values) : IRandom
    {
        private readonly int[] _values =
            values.Length > 0 ? values : throw new ArgumentException("At least one value is required.");

        private int _draws;

        public int Next(int maxValue)
        {
            var value = _values[Math.Min(_draws, _values.Length - 1)];
            _draws++;
            return value;
        }
    }

    /// <summary>
    /// A 5×5 board one swap away from CRANE on row 3: swapping the R at (2,1) down
    /// into (3,1) completes C-R-A-N-E. Every other letter is Q, which no test
    /// dictionary contains, so nothing else can ever match.
    /// </summary>
    private static Board WordWaitingBoard() => FromRows(
        "QQQQQ",
        "QQQQQ",
        "QRQQQ",
        "CQANE",
        "QQQQQ");

    /// <summary>Engine over the given board whose spawns all come out as the config's only letter.</summary>
    private static GameEngine EngineOver(Board board, string letters, IRandom rng, params string[] words) =>
        new(Config(letters), Finder(words), rng, board);

    private static List<(int Row, int Col)> AllCells(Board board)
    {
        var cells = new List<(int Row, int Col)>(board.Size * board.Size);
        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
                cells.Add((row, col));
        }

        return cells;
    }

    // ---- invalid swaps ------------------------------------------------------

    [Theory]
    [InlineData(0, 0, 1, 1)] // diagonal
    [InlineData(0, 0, 0, 2)] // distance 2
    [InlineData(2, 2, 2, 2)] // same cell
    [InlineData(-1, 0, 0, 0)] // out of bounds
    [InlineData(0, 0, 5, 0)] // out of bounds
    public void TrySwap_InvalidPair_ThrowsAndLeavesBoardUnchanged(int ar, int ac, int br, int bc)
    {
        var engine = EngineOver(WordWaitingBoard(), "Q", new StandardRandom(1), "crane");
        var before = engine.Board.Clone();

        Assert.Throws<InvalidOperationException>(() => engine.TrySwap((ar, ac), (br, bc)));

        Assert.True(engine.Board.EqualsContent(before));
        Assert.Equal(0, engine.Score);
    }

    // ---- successful swap: event order & board invariant ---------------------

    [Fact]
    public void TrySwap_FormingWord_EmitsEventsInOrderAndFullBoard()
    {
        // Spawns are all Q (the only configured letter) and Q is in no dictionary
        // word, so this move has exactly one wave.
        var engine = EngineOver(WordWaitingBoard(), "Q", new StandardRandom(1), "crane");

        var events = engine.TrySwap((2, 1), (3, 1));

        var types = events.Select(e => e.GetType()).ToArray();
        Assert.Equal(
        [
            typeof(SwapApplied), typeof(WaveStarted), typeof(TilesRemoved),
            typeof(TilesFell), typeof(TilesSpawned), typeof(MoveFinished),
        ], types);

        var applied = (SwapApplied)events[0];
        Assert.Equal(new TilePos(2, 1), applied.A);
        Assert.Equal(new TilePos(3, 1), applied.B);

        Assert.Equal(0, ((WaveStarted)events[1]).Index);

        var removed = (TilesRemoved)events[2];
        // The word is CRANE on row 3; (3,1) holds the swapped-in R (id 11).
        Assert.All(removed.Tiles, t => Assert.Equal("crane", t.Word));
        Assert.Equal(
            new[] { (3, 0), (3, 1), (3, 2), (3, 3), (3, 4) },
            removed.Tiles.Select(t => (t.Pos.Row, t.Pos.Col)));
        Assert.Equal(new[] { 15, 11, 17, 18, 19 }, removed.Tiles.Select(t => t.TileId));

        // Row 3 emptied → rows 0-2 fall by one in every column: 3 × 5 = 15 falls.
        Assert.Equal(15, ((TilesFell)events[3]).Moves.Count);

        var spawned = (TilesSpawned)events[4];
        Assert.Equal(
            new[] { (25, 'Q', 0, 0), (26, 'Q', 0, 1), (27, 'Q', 0, 2), (28, 'Q', 0, 3), (29, 'Q', 0, 4) },
            spawned.Tiles.Select(t => (t.TileId, t.Letter, t.Row, t.Col)));

        var finished = (MoveFinished)events[5];
        Assert.Equal(new MoveResult(Success: true, WordsFormed: 1, ComboDepth: 0, Score: 5), finished.Result);

        // Board invariant: full again, every letter from the configured alphabet.
        Assert.Equal(25, engine.Board.Cells.Count());
        Assert.All(engine.Board.Cells, c => Assert.Equal('Q', c.Tile.Letter));
        Assert.Equal(30, engine.Board.NextTileId);
        Assert.Equal(5, engine.Score); // 5-letter word × (1 + wave 0) = 5
    }

    // ---- failed swap --------------------------------------------------------

    [Fact]
    public void TrySwap_NoWordFormed_RevertsBoardAndKeepsScore()
    {
        var board = WordWaitingBoard();
        var engine = EngineOver(board, "Q", new StandardRandom(1), "crane");
        var before = board.Clone();

        var events = engine.TrySwap((0, 0), (0, 1)); // two Qs swap: no word can appear

        Assert.Equal(
        [
            typeof(SwapApplied), typeof(SwapReverted), typeof(MoveFinished),
        ], events.Select(e => e.GetType()).ToArray());

        var reverted = (SwapReverted)events[1];
        Assert.Equal(new TilePos(0, 0), reverted.A);
        Assert.Equal(new TilePos(0, 1), reverted.B);

        Assert.Equal(new MoveResult(Success: false, WordsFormed: 0, ComboDepth: 0, Score: 0),
            ((MoveFinished)events[2]).Result);

        Assert.True(board.EqualsContent(before), "the board is exactly as before the move");
        Assert.Equal(0, engine.Score);
    }

    // ---- combo: removal + fall + spawn assembles a second word ---------------

    [Fact]
    public void TrySwap_ComboWave_SecondWordFormsAndScoreArithmeticHolds()
    {
        // Column 2 (top→bottom) is O,O,L,?,S where ? is the A of the horizontal
        // CRANE on row 3. Clearing row 3 makes the column's tiles fall one row and
        // the spawn at (0,2) — scripted to T via the rng — completes a vertical
        // TOOLS, which wave 1 then clears. CRANE and TOOLS share no letters, so no
        // one-bend path can alias either word and perturb the removal sets.
        var board = FromRows(
            "QQOQQ",
            "QQOQQ",
            "QRLQQ",
            "CQANE",
            "QQSQQ");

        // Letters "QT": index 0 → Q, 1 → T. Wave-0 spawns (columns 0..4) draw
        // Q, Q, T, Q, Q; every later draw stays at Q. Step 18's wave-0 mutation
        // therefore picks the only eligible letter (Q), its first carrier (0,0)
        // and — never drawing T in the bounded redraws (every draw is 0) — falls
        // back to the first different alphabet letter: Q→T at (0,0). Wave 1's
        // mutation analogously hits (0,1), the first Q once (0,0) turned T.
        var engine = EngineOver(board, "QT",
            new SequenceRandom(0, 0, 1, 0, 0), "crane", "tools");

        var events = engine.TrySwap((2, 1), (3, 1)); // completes CRANE on row 3

        // One full wave per combo step, always the same shape (each aged once).
        Assert.Equal(
        [
            typeof(SwapApplied),
            typeof(WaveStarted), typeof(TilesRemoved), typeof(TilesFell), typeof(TilesSpawned), typeof(TileMutated),
            typeof(WaveStarted), typeof(TilesRemoved), typeof(TilesFell), typeof(TilesSpawned), typeof(TileMutated),
            typeof(MoveFinished),
        ], events.Select(e => e.GetType()).ToArray());

        Assert.Equal(0, ((WaveStarted)events[1]).Index);
        Assert.Equal(1, ((WaveStarted)events[6]).Index);

        // Wave 0: only the horizontal CRANE (ids 15, 11, 17, 18, 19 — (3,1) is the swapped-in R).
        var wave0Removed = (TilesRemoved)events[2];
        Assert.All(wave0Removed.Tiles, t => Assert.Equal("crane", t.Word));
        Assert.Equal(new[] { 15, 11, 17, 18, 19 }, wave0Removed.Tiles.Select(t => t.TileId));
        Assert.Equal(15, ((TilesFell)events[3]).Moves.Count);

        var wave0Spawned = (TilesSpawned)events[4];
        Assert.Equal('T', wave0Spawned.Tiles.Single(t => t.Col == 2).Letter); // the scripted T at (0,2)
        Assert.All(wave0Spawned.Tiles.Where(t => t.Col != 2), t => Assert.Equal('Q', t.Letter));

        // Wave-0 aging: the spawned tile at (0,0) (id 25) turned Q→T in place.
        Assert.Equal(new TileMutated(25, 'Q', 'T', new TilePos(0, 0)), events[5]);

        // Wave 1: the vertical TOOLS in column 2 — T spawned (27) plus the fallen
        // O, O, L (2, 7, 12) and the original S (22).
        var wave1Removed = (TilesRemoved)events[7];
        Assert.All(wave1Removed.Tiles, t => Assert.Equal("tools", t.Word));
        Assert.Equal(new[] { 27, 2, 7, 12, 22 }, wave1Removed.Tiles.Select(t => t.TileId));
        Assert.Equal(
            new[] { (0, 2), (1, 2), (2, 2), (3, 2), (4, 2) },
            wave1Removed.Tiles.Select(t => (t.Pos.Row, t.Pos.Col)));

        // Whole column removed → nothing above anything → no falls; 5 fresh Q tiles.
        Assert.Empty(((TilesFell)events[8]).Moves);
        Assert.Equal(5, ((TilesSpawned)events[9]).Tiles.Count);

        // Wave-1 aging: the wave-0 spawn at (0,1) (id 26) turned Q→T in place.
        Assert.Equal(new TileMutated(26, 'Q', 'T', new TilePos(0, 1)), events[10]);

        // Score arithmetic: 5 letters × 1 (wave 0) + 5 letters × 2 (wave 1) = 15.
        var finished = (MoveFinished)events[11];
        Assert.Equal(new MoveResult(Success: true, WordsFormed: 2, ComboDepth: 1, Score: 15), finished.Result);
        Assert.Equal(15, engine.Score);

        Assert.Equal(25, engine.Board.Cells.Count());
    }

    // ---- combo cap (Step 17) --------------------------------------------------

    /// <summary>
    /// The pathological engine: 5×5 all 'A', alphabet "A", MinWordLength 3, a
    /// one-word "aaa" dictionary. After every wave's gravity+spawn the board is
    /// again nothing but A's, and any anchor sits in a 3-A line — so every cascade
    /// (swap or shuffle) provably finds new words forever. Exactly the case the
    /// combo cap exists for.
    /// </summary>
    private static GameEngine PathologicalEngine(int maxComboWaves = 10, bool allowCombos = true) =>
        new(
            GameConfig.Default with
            {
                BoardSize = 5,
                Letters = "A",
                MinWordLength = 3,
                MaxComboWaves = maxComboWaves,
                AllowCombos = allowCombos,
            },
            Finder("aaa"),
            new StandardRandom(17),
            FromRows("AAAAA", "AAAAA", "AAAAA", "AAAAA", "AAAAA"));

    [Fact]
    public void TrySwap_PathologicalEndlessCascade_TerminatesAtDefaultCap()
    {
        var engine = PathologicalEngine();

        var events = engine.TrySwap((0, 0), (0, 1)); // would cascade forever un-capped

        // Exactly the allowed waves: the first + MaxComboWaves combo waves — the
        // natural wave count is infinite, so min(natural, 1 + cap) = 1 + cap.
        Assert.Equal(1 + engine.Config.MaxComboWaves, events.Count(e => e is WaveStarted));
        Assert.Equal(11, events.Count(e => e is WaveStarted)); // the default cap is 10
        Assert.Equal(
            Enumerable.Range(0, 11),
            events.OfType<WaveStarted>().Select(w => w.Index));

        // The log ends as usual even though the cascade was truncated.
        var finished = Assert.IsType<MoveFinished>(events[^1]);
        Assert.True(finished.Result.Success);
        Assert.Equal(engine.Config.MaxComboWaves, finished.Result.ComboDepth);
        Assert.True(finished.Result.WordsFormed > 11);

        // Board invariants hold on the truncated cascade's final board: N² tiles,
        // every letter from the (one-letter) alphabet.
        Assert.Equal(25, engine.Board.Cells.Count());
        Assert.All(engine.Board.Cells, c => Assert.Equal('A', c.Tile.Letter));
    }

    [Fact]
    public void TrySwap_PathologicalEndlessCascade_CustomCapHonored()
    {
        var engine = PathologicalEngine(maxComboWaves: 2);

        var events = engine.TrySwap((0, 0), (0, 1));

        Assert.Equal(3, events.Count(e => e is WaveStarted)); // 1 first wave + 2 combo waves
        var finished = Assert.IsType<MoveFinished>(events[^1]);
        Assert.Equal(2, finished.Result.ComboDepth);
        Assert.Equal(25, engine.Board.Cells.Count());
        Assert.All(engine.Board.Cells, c => Assert.Equal('A', c.Tile.Letter));
    }

    [Fact]
    public void Shuffle_PathologicalEndlessCascade_TerminatesAtCap()
    {
        var engine = PathologicalEngine();

        var events = engine.Shuffle();

        // The shuffle's auto-clear cascade runs through the same capped loop.
        Assert.Equal(1 + engine.Config.MaxComboWaves, events.Count(e => e is WaveStarted));
        var finished = Assert.IsType<MoveFinished>(events[^1]);
        Assert.True(finished.Result.Success);
        Assert.Equal(engine.Config.MaxComboWaves, finished.Result.ComboDepth);
        Assert.Equal(25, engine.Board.Cells.Count());
        Assert.All(engine.Board.Cells, c => Assert.Equal('A', c.Tile.Letter));
    }

    [Fact]
    public void TrySwap_CapLargerThanNaturalCascade_PlaysEveryNaturalWave()
    {
        // WordWaitingBoard's CRANE move cascades exactly one wave (the spawns are
        // all Q, and no Q word exists) — a cap of 1 still allows 2 waves, so the
        // min(natural, 1 + cap) rule plays the natural 1 and truncates nothing.
        var engine = new GameEngine(
            GameConfig.Default with
            {
                BoardSize = 5,
                Letters = "Q",
                MinWordLength = 5,
                MaxComboWaves = 1,
                Luck = 0,
                MutationMode = MutationMode.Random,
            },
            Finder("crane"),
            new StandardRandom(1),
            WordWaitingBoard());

        var events = engine.TrySwap((2, 1), (3, 1));

        Assert.Single(events.Where(e => e is WaveStarted));
        Assert.Equal(
            new MoveResult(Success: true, WordsFormed: 1, ComboDepth: 0, Score: 5),
            ((MoveFinished)events[^1]).Result);
    }

    // ---- gameplay toggles (Step 23): combos off ------------------------------

    /// <summary>
    /// The would-be-combo move: the same board and rng script as
    /// <see cref="TrySwap_ComboWave_SecondWordFormsAndScoreArithmeticHolds"/>, where
    /// clearing CRANE makes the column fall and the scripted T spawn complete a
    /// vertical TOOLS. With <c>AllowCombos = false</c> the move resolves strictly in
    /// wave 0 (the aging mutation still applies), wave 1 never starts, and TOOLS
    /// stays on the final board as a dormant word.
    /// </summary>
    [Fact]
    public void TrySwap_CombosOff_ComboMoveResolvesSingleWave_DormantWordRemains()
    {
        var board = FromRows(
            "QQOQQ",
            "QQOQQ",
            "QRLQQ",
            "CQANE",
            "QQSQQ");

        var engine = new GameEngine(
            Config("QT") with { AllowCombos = false },
            Finder("crane", "tools"),
            new SequenceRandom(0, 0, 1, 0, 0),
            board);

        var events = engine.TrySwap((2, 1), (3, 1)); // completes CRANE on row 3

        // One wave, aged exactly once as ever — but no second wave, ever.
        Assert.Equal(
        [
            typeof(SwapApplied),
            typeof(WaveStarted), typeof(TilesRemoved), typeof(TilesFell), typeof(TilesSpawned), typeof(TileMutated),
            typeof(MoveFinished),
        ], events.Select(e => e.GetType()).ToArray());
        Assert.Equal(0, Assert.IsType<WaveStarted>(events[1]).Index);

        var removed = (TilesRemoved)events[2];
        Assert.All(removed.Tiles, t => Assert.Equal("crane", t.Word));
        Assert.Equal(new[] { 15, 11, 17, 18, 19 }, removed.Tiles.Select(t => t.TileId));

        var finished = (MoveFinished)events[^1];
        Assert.Equal(new MoveResult(Success: true, WordsFormed: 1, ComboDepth: 0, Score: 5), finished.Result);
        Assert.Equal(5, engine.Score);

        // The dormant word: the scripted T spawn completed TOOLS in column 2, and
        // with combos off nothing swept it — it is still on the final board.
        var dormant = engine.Finder.FindWords(engine.Board, AllCells(engine.Board), 5);
        var word = Assert.Single(dormant);
        Assert.Equal("tools", word.Word);
        Assert.Equal(new[] { (0, 2), (1, 2), (2, 2), (3, 2), (4, 2) }, word.Path);

        // Contrast: the same board and script with combos ON plays the second wave
        // (this is the scenario the combo test above proves in full).
        var twin = new GameEngine(
            Config("QT"),
            Finder("crane", "tools"),
            new SequenceRandom(0, 0, 1, 0, 0),
            FromRows("QQOQQ", "QQOQQ", "QRLQQ", "CQANE", "QQSQQ"));
        Assert.Equal(2, twin.TrySwap((2, 1), (3, 1)).Count(e => e is WaveStarted));
    }

    /// <summary>
    /// Dormant words are picked up by anchored swaps only: TOOLS lies dormant in
    /// column 2 (no background scan ever clears it), and a swap elsewhere that
    /// completes TOLLS through row 3 — crossing the dormant word's L at (3,2) and
    /// S at (4,2) via its bent twin path — removes those cells with the new word.
    /// Afterwards the board hosts no word at all: the dormant word was broken by
    /// the removal, not swept.
    /// </summary>
    [Fact]
    public void TrySwap_CombosOff_DormantWordClearsWhenLaterAnchoredSwapCrossesIt()
    {
        var board = FromRows(
            "QQTQQ",
            "QQOQQ",
            "QOOQQ",
            "TQLLS",
            "QQSQQ");
        var engine = new GameEngine(
            Config("Q") with { AllowCombos = false },
            Finder("tools", "tolls"),
            new StandardRandom(1),
            board);

        // The dormant word is really there before the move (and nothing swept it).
        Assert.Equal("tools", Assert.Single(engine.Finder.FindWords(board, AllCells(board), 5)).Word);

        var events = engine.TrySwap((2, 1), (3, 1)); // O drops in → TOLLS on row 3

        Assert.Single(events.Where(e => e is WaveStarted));
        var removed = (TilesRemoved)events[2];
        Assert.All(removed.Tiles, t => Assert.Equal("tolls", t.Word));

        // TOLLS comes straight along row 3 AND bent through the S at (4,2) (one
        // bend down-left from (3,3)) — two overlapping words, one union removal.
        // The anchored pickup: the removal crosses the dormant word at its L (3,2)
        // and S (4,2).
        Assert.Equal(
            new[] { (3, 0), (3, 1), (3, 2), (3, 3), (3, 4), (4, 2) },
            removed.Tiles.Select(t => (t.Pos.Row, t.Pos.Col)));

        var finished = (MoveFinished)events[^1];
        Assert.Equal(new MoveResult(Success: true, WordsFormed: 2, ComboDepth: 0, Score: 10), finished.Result);

        // The dormant word is gone — broken by the removal, with no new word formed.
        Assert.Empty(engine.Finder.FindWords(engine.Board, AllCells(engine.Board), 5));
        Assert.Equal(25, engine.Board.Cells.Count());
    }

    /// <summary>
    /// Combos off tames the pathological cascade everywhere, the shuffle's
    /// auto-clear included: its first wave clears words, no second wave starts, and
    /// the shuffled board may legitimately keep dormant words (here: every line of
    /// the all-A board still reads "aaa").
    /// </summary>
    [Fact]
    public void Shuffle_CombosOff_AutoClearRunsFirstWaveOnly_DormantWordsMayRemain()
    {
        var engine = PathologicalEngine(allowCombos: false);

        var events = engine.Shuffle();

        var wave = Assert.Single(events.OfType<WaveStarted>());
        Assert.Equal(0, wave.Index);
        var finished = Assert.IsType<MoveFinished>(events[^1]);
        Assert.True(finished.Result.Success);
        Assert.True(finished.Result.WordsFormed > 0); // the first wave really cleared words
        Assert.Equal(0, finished.Result.ComboDepth);

        // Dormant words remain on the settled board — combos on would have kept sweeping.
        Assert.NotEmpty(engine.Finder.FindWords(engine.Board, AllCells(engine.Board), 3));
        Assert.Equal(25, engine.Board.Cells.Count());
        Assert.All(engine.Board.Cells, c => Assert.Equal('A', c.Tile.Letter));
    }

    // ---- gameplay toggles (Step 23): bent paths off ---------------------------

    /// <summary>
    /// Bent paths off makes an L-shaped-only word unplayable: the board's single
    /// valid move completes CRANE through a one-bend path, so with
    /// <c>AllowBentPaths = false</c> the hint finds nothing, the dead-board check
    /// reports dead, and playing the swap reverts. Straight words are unaffected,
    /// and the same L-board with the default (bent on) plays the move fine.
    /// </summary>
    [Fact]
    public void BentPathsOff_LShapedWordUnplayable_StraightWordsStillFound()
    {
        // CRANE needs C-R-A along row 0, then one bend down to N and E.
        var board = FromRows(
            "CRAQQ",
            "QQNQQ",
            "QQQEQ",
            "QQQQQ",
            "QQQQQ");

        var straightOnly = new GameEngine(
            Config("Q") with { AllowBentPaths = false },
            Finder("crane"),
            new StandardRandom(1),
            board);

        Assert.False(straightOnly.HasAnyValidSwap());
        Assert.Null(straightOnly.FindAnyValidSwap());

        // Playing the would-be L move: no straight word forms → the swap reverts.
        var before = board.Clone();
        var events = straightOnly.TrySwap((2, 2), (2, 3));
        Assert.Equal(
            [typeof(SwapApplied), typeof(SwapReverted), typeof(MoveFinished)],
            events.Select(e => e.GetType()).ToArray());
        Assert.True(board.EqualsContent(before));

        // Straight words still count with the flag off…
        var straightWord = new GameEngine(
            Config("Q") with { AllowBentPaths = false },
            Finder("crane"),
            new StandardRandom(1),
            WordWaitingBoard());
        Assert.True(straightWord.HasAnyValidSwap());
        Assert.Equal(((2, 1), (3, 1)), straightWord.FindAnyValidSwap());

        // …and the same L-board plays fine with the default (bent on): the hint
        // answers the L-swap and the move succeeds.
        var bent = new GameEngine(Config("Q"), Finder("crane"), new StandardRandom(1), board.Clone());
        Assert.True(bent.HasAnyValidSwap());
        Assert.Equal(((2, 2), (2, 3)), bent.FindAnyValidSwap());
        var play = (MoveFinished)bent.TrySwap((2, 2), (2, 3)).Last(e => e is MoveFinished);
        Assert.True(play.Result.Success);
        Assert.Equal(1, play.Result.WordsFormed);
    }

    // ---- tile id invariants ---------------------------------------------------

    [Fact]
    public void TrySwap_TileIdInvariants_RemovedExisted_SpawnedFresh_FellKeptIds()
    {
        var board = WordWaitingBoard();
        var engine = EngineOver(board, "Q", new StandardRandom(1), "crane");

        var beforeIds = board.Cells.Select(c => c.Tile.Id).ToHashSet();
        var beforeById = board.Cells.ToDictionary(c => c.Tile.Id, c => (c.Tile, c.Row, c.Col));
        var nextIdBefore = board.NextTileId;

        var events = engine.TrySwap((2, 1), (3, 1));
        var removed = (TilesRemoved)events.Single(e => e is TilesRemoved);
        var fell = (TilesFell)events.Single(e => e is TilesFell);
        var spawned = (TilesSpawned)events.Single(e => e is TilesSpawned);

        // Removed ids all existed before the move (the swap moved id 11 into (3,1)).
        Assert.All(removed.Tiles, t => Assert.Contains(t.TileId, beforeIds));

        // Spawned ids are fresh, sequential from the board's counter.
        Assert.All(spawned.Tiles, t => Assert.DoesNotContain(t.TileId, beforeIds));
        Assert.Equal(
            Enumerable.Range(nextIdBefore, spawned.Tiles.Count),
            spawned.Tiles.Select(t => t.TileId));
        Assert.Equal(nextIdBefore + 5, board.NextTileId);

        // Fell tiles keep their id and letter, landing exactly at (ToRow, Col).
        Assert.All(fell.Moves, m =>
        {
            Assert.True(m.ToRow > m.FromRow, "gravity only moves tiles down");
            var (tile, _, _) = beforeById[m.TileId];
            var landed = board[m.ToRow, m.Col]!;
            Assert.Equal(tile.Letter, landed.Letter);
            Assert.Equal(m.TileId, landed.Id);
        });

        // Id bookkeeping closes: the board afterwards holds exactly the pre-move
        // survivors plus the fresh spawns, and nothing that was removed.
        var afterIds = board.Cells.Select(c => c.Tile.Id).ToHashSet();
        var removedIds = removed.Tiles.Select(t => t.TileId).ToHashSet();
        Assert.Empty(afterIds.Intersect(removedIds));
        Assert.Equal(
            beforeIds.Except(removedIds).OrderBy(i => i),
            afterIds.Intersect(beforeIds).OrderBy(i => i));
        Assert.Equal(
            spawned.Tiles.Select(t => t.TileId).OrderBy(i => i),
            afterIds.Except(beforeIds).OrderBy(i => i));
    }

    // ---- HasAnyValidSwap -------------------------------------------------------

    [Fact]
    public void HasAnyValidSwap_TrueWhenASwapCompletesAWord()
    {
        var engine = EngineOver(WordWaitingBoard(), "Q", new StandardRandom(1), "crane");

        Assert.True(engine.HasAnyValidSwap());
    }

    [Fact]
    public void HasAnyValidSwap_FalseOnBoardWithoutAnyWordSwap()
    {
        // All Qs with a dictionary that has no Q words: no swap can ever match.
        var engine = EngineOver(FromRows("QQQQQ", "QQQQQ", "QQQQQ", "QQQQQ", "QQQQQ"),
            "Q", new StandardRandom(1), "crane");

        Assert.False(engine.HasAnyValidSwap());
    }

    // ---- FindAnyValidSwap -------------------------------------------------------

    [Fact]
    public void FindAnyValidSwap_ReturnedPairFormsAWordWithoutMutatingTheBoard()
    {
        // WordWaitingBoard's only valid swap is the R at (2,1) dropping into (3,1)
        // to complete CRANE — and the row-major scan reaches exactly that pair.
        var board = WordWaitingBoard();
        var engine = EngineOver(board, "Q", new StandardRandom(1), "crane");
        var before = board.Clone();

        var found = engine.FindAnyValidSwap();
        Assert.NotNull(found);
        var swap = found.Value;
        Assert.Equal(((2, 1), (3, 1)), swap);

        // The reported pair really forms a word: played on a twin engine over a
        // clone, the same swap must succeed with words cleared.
        var twin = EngineOver(board.Clone(), "Q", new StandardRandom(1), "crane");
        var finished = (MoveFinished)twin.TrySwap(swap.A, swap.B).Last(e => e is MoveFinished);
        Assert.True(finished.Result.Success);
        Assert.True(finished.Result.WordsFormed > 0);

        // And the search itself left the original board untouched.
        Assert.True(board.EqualsContent(before));
        Assert.Equal(0, engine.Score);
    }

    [Fact]
    public void FindAnyValidSwap_DeadBoard_ReturnsNull()
    {
        var engine = EngineOver(FromRows("QQQQQ", "QQQQQ", "QQQQQ", "QQQQQ", "QQQQQ"),
            "Q", new StandardRandom(1), "crane");

        Assert.Null(engine.FindAnyValidSwap());
    }

    [Fact]
    public void FindAnyValidSwap_MultipleOptions_PicksRowMajorRightFirst()
    {
        // (0,0) can complete a word in BOTH directions: right-swap gives STARE on
        // row 0, down-swap gives CTOYS in column 0 (both in the tiny dictionary,
        // proven by the twin plays below). The scan must report the right-neighbor
        // pair of the first cell, not the down one.
        var board = FromRows(
            "TSARE",
            "CQQQQ",
            "OQQQQ",
            "YQQQQ",
            "SQQQQ");
        var engine = EngineOver(board, "Q", new StandardRandom(1), "stare", "ctoys");

        Assert.Equal(((0, 0), (0, 1)), engine.FindAnyValidSwap());

        // Both candidates were genuinely valid — the choice was the order, not luck.
        var rightTwin = EngineOver(board.Clone(), "Q", new StandardRandom(1), "stare", "ctoys");
        var rightPlay = (MoveFinished)rightTwin.TrySwap((0, 0), (0, 1)).Last(e => e is MoveFinished);
        Assert.True(rightPlay.Result.Success);

        var downTwin = EngineOver(board.Clone(), "Q", new StandardRandom(1), "stare", "ctoys");
        var downPlay = (MoveFinished)downTwin.TrySwap((0, 0), (1, 0)).Last(e => e is MoveFinished);
        Assert.True(downPlay.Result.Success);
    }

    // ---- generation retry -------------------------------------------------------

    [Fact]
    public void Ctor_RetriesUntilValidSwap_AndReportsAttemptCount()
    {
        // Real dictionary on a default 8×8: a random board essentially always has a
        // valid swap on the first or second attempt; the assertion pins the success
        // path (attempts used < budget, board really playable).
        var trie = new DictionaryService(FindRepoFile("data", "words-10k.txt")).Trie;
        var cfg = GameConfig.Default with { Seed = 20260817 };
        var engine = new GameEngine(cfg, new WordFinder(trie), new StandardRandom(cfg.Seed!.Value));

        Assert.True(engine.GenerationAttemptsUsed >= 1);
        Assert.True(engine.GenerationAttemptsUsed < cfg.SpawnAttempts);
        Assert.True(engine.HasAnyValidSwap());
        Assert.Equal(64, engine.Board.Cells.Count());
    }

    [Fact]
    public void Ctor_ExhaustedSpawnAttempts_UsesLastBoardAndReportsIt()
    {
        // Letters "Q" + a dictionary without Q words: every candidate board is dead,
        // so the retry budget runs out and the last board is used as-is.
        var engine = new GameEngine(Config("Q", spawnAttempts: 5), Finder("crane"), new StandardRandom(3));

        Assert.Equal(5, engine.GenerationAttemptsUsed);
        Assert.False(engine.HasAnyValidSwap());
        Assert.Equal(25, engine.Board.Cells.Count());
    }

    // ---- Restart ------------------------------------------------------------------

    [Fact]
    public void Restart_RegeneratesFullBoardAndResetsScore()
    {
        var engine = EngineOver(WordWaitingBoard(), "Q", new StandardRandom(11), "crane");
        engine.TrySwap((2, 1), (3, 1));
        Assert.Equal(5, engine.Score);

        engine.Restart();

        Assert.Equal(0, engine.Score);
        Assert.True(engine.GenerationAttemptsUsed >= 1);
        Assert.Equal(25, engine.Board.Cells.Count());
        Assert.All(engine.Board.Cells, c => Assert.Contains(c.Tile.Letter, "Q"));
    }

    // ---- Shuffle --------------------------------------------------------------------

    [Fact]
    public void Shuffle_RunsCascadeFromScratchAndClearsAccidentalWords()
    {
        // The board already contains CRANE on row 3 — a shuffle must never leave a
        // finished word lying around. The rng scripts BoardGenerator.Shuffle's
        // Fisher–Yates to be the identity (draw i for Next(i+1), i = 24..1), so the
        // shuffled board is byte-for-byte the same and the cascade provably has a
        // word to clear; every later draw stays at index 1 → 'C' spawns, and the
        // Step-18 mutation picks eligible letter #2 (the Q's), carrier #2 (1,1)
        // and draws 'C' on its first redraw — aging that tile Q→C.
        var board = FromRows(
            "QQQQQ",
            "QQQQQ",
            "QQQQQ",
            "CRANE",
            "QQQQQ");

        var identity = Enumerable.Range(1, 24).Reverse().ToArray(); // 24, 23, …, 1
        var engine = EngineOver(board, "QC", new SequenceRandom(identity), "crane");

        var events = engine.Shuffle();

        Assert.Equal(
        [
            typeof(WaveStarted), typeof(TilesRemoved), typeof(TilesFell), typeof(TilesSpawned),
            typeof(TileMutated), typeof(MoveFinished),
        ], events.Select(e => e.GetType()).ToArray());

        var removed = (TilesRemoved)events[1];
        Assert.All(removed.Tiles, t => Assert.Equal("crane", t.Word));
        Assert.Equal(new[] { 15, 16, 17, 18, 19 }, removed.Tiles.Select(t => t.TileId));

        // The aging: the Q at (1,1) (id 1) became C in place.
        Assert.Equal(new TileMutated(1, 'Q', 'C', new TilePos(1, 1)), events[4]);

        Assert.Equal(new MoveResult(Success: true, WordsFormed: 1, ComboDepth: 0, Score: 5),
            ((MoveFinished)events[5]).Result);
        Assert.Equal(5, engine.Score);

        // No finished word survives the shuffle, and the board is full again.
        Assert.Empty(engine.Finder.FindWords(engine.Board, AllCells(engine.Board), 5));
        Assert.Equal(25, engine.Board.Cells.Count());
    }

    // ---- letter mutation / board aging (Step 18) ------------------------------

    /// <summary>
    /// The basic aging scenario: CRANE clears, all spawns are Q (scripted), so the
    /// post-wave board is 25 Q's — one eligible letter, one scripted carrier cell
    /// (0,0), and the alphabet "QT" offers only T. The Q at (0,0) must become T,
    /// with every invariant of the event and the board holding.
    /// </summary>
    [Fact]
    public void TrySwap_Mutation_ChangesOneEligibleTileToADifferentAlphabetLetter()
    {
        var engine = EngineOver(WordWaitingBoard(), "QT",
            new SequenceRandom(0, 0, 0, 0, 0), "crane");

        var events = engine.TrySwap((2, 1), (3, 1));

        // One wave, aged exactly once — the mutation sits right after the spawns.
        Assert.Equal(
        [
            typeof(SwapApplied),
            typeof(WaveStarted), typeof(TilesRemoved), typeof(TilesFell), typeof(TilesSpawned),
            typeof(TileMutated),
            typeof(MoveFinished),
        ], events.Select(e => e.GetType()).ToArray());

        var mutation = Assert.IsType<TileMutated>(events[5]);

        // The old letter occurred more than twice on the pre-mutation board — which
        // is the post-move board with the single change undone (spawns and falls
        // never alter letters, only the aging does).
        var preMutation = engine.Board.Clone();
        preMutation[mutation.Pos.Row, mutation.Pos.Col] = new Tile(mutation.TileId, mutation.OldLetter);
        Assert.True(
            preMutation.Cells.Count(c => c.Tile.Letter == mutation.OldLetter) > 2,
            "the aged letter occurred more than twice before the mutation");

        // Exactly one tile changed between that board and the final one: the event's.
        var changed = new List<(int Row, int Col)>();
        for (var row = 0; row < engine.Board.Size; row++)
        {
            for (var col = 0; col < engine.Board.Size; col++)
                if (preMutation[row, col] != engine.Board[row, col])
                    changed.Add((row, col));
        }

        Assert.Equal((mutation.Pos.Row, mutation.Pos.Col), Assert.Single(changed));
        Assert.Equal(mutation.TileId, engine.Board[mutation.Pos.Row, mutation.Pos.Col]!.Id); // same id
        Assert.Contains(mutation.NewLetter, engine.Config.Letters);                          // from the alphabet
        Assert.NotEqual(mutation.OldLetter, mutation.NewLetter);                             // and different

        // The scripted draws: the spawned (0,0) tile (id 25), Q→T via the fallback.
        Assert.Equal(new TileMutated(25, 'Q', 'T', new TilePos(0, 0)), mutation);

        // Board invariant with the mutation in play: full, letters ∈ alphabet.
        Assert.Equal(25, engine.Board.Cells.Count());
        Assert.All(engine.Board.Cells, c => Assert.Contains(c.Tile.Letter, engine.Config.Letters));
    }

    /// <summary>
    /// Structural property at real-random draws: every wave that had words aged
    /// exactly once, each <see cref="TileMutated"/> immediately following its
    /// wave's <see cref="TilesSpawned"/>.
    /// </summary>
    [Fact]
    public void TrySwap_Mutation_EmittedOncePerWaveWithWords()
    {
        var board = FromRows(
            "QQQQQ",
            "QQOQQ",
            "QRLQQ",
            "CQANE",
            "QQSQQ");
        var engine = EngineOver(board, "QT", new StandardRandom(7), "crane", "tools");

        var events = engine.TrySwap((2, 1), (3, 1));

        var waves = events.Count(e => e is WaveStarted);
        Assert.True(waves >= 1);
        Assert.Equal(waves, events.Count(e => e is TileMutated)); // one aging per wave
        for (var i = 1; i < events.Count; i++)
        {
            if (events[i] is TileMutated)
                Assert.IsType<TilesSpawned>(events[i - 1]); // …and it follows the spawns
        }
    }

    /// <summary>
    /// No letter over count 2 anywhere — before or after the wave — so nothing can
    /// age: no <see cref="TileMutated"/>, and the move still succeeds normally.
    /// 25 pairwise-distinct letters (one letter repeats once, still ≤ 2), the swap
    /// completes CRANE, and the scripted spawns (A,B,C,D,E) keep every count at ≤ 2.
    /// </summary>
    [Fact]
    public void TrySwap_NoLetterExceedsTwo_NoMutationEvent()
    {
        var board = FromRows(
            "FGHIJ",
            "KLMNO", // N repeats (1,3)/(3,3) — count 2, still not eligible
            "PRSTU",
            "CQANE",
            "VWXYZ");
        var engine = EngineOver(board, "ABCDE",
            new SequenceRandom(0, 1, 2, 3, 4), "crane");

        var events = engine.TrySwap((2, 1), (3, 1)); // R drops into row 3 → CRANE

        Assert.True(((MoveFinished)events[^1]).Result.Success);
        Assert.Empty(events.OfType<TileMutated>());
        Assert.Equal(25, engine.Board.Cells.Count());
    }

    /// <summary>
    /// A single-letter alphabet ("AA") has nothing different to become: the aging
    /// is skipped every wave — no event — while the pathological cascade still
    /// runs, succeeds and stops at the cap.
    /// </summary>
    [Fact]
    public void TrySwap_SingleLetterAlphabet_NoMutationButMoveSucceeds()
    {
        var engine = new GameEngine(
            GameConfig.Default with
            {
                BoardSize = 5,
                Letters = "AA",
                MinWordLength = 3,
                MaxComboWaves = 4,
            },
            Finder("aaa"),
            new StandardRandom(17),
            FromRows("AAAAA", "AAAAA", "AAAAA", "AAAAA", "AAAAA"));

        var events = engine.TrySwap((0, 0), (0, 1));

        Assert.Equal(1 + 4, events.Count(e => e is WaveStarted)); // capped as ever
        Assert.Empty(events.OfType<TileMutated>()); // nothing to become
        var finished = Assert.IsType<MoveFinished>(events[^1]);
        Assert.True(finished.Result.Success);
        Assert.Equal(4, finished.Result.ComboDepth);
        Assert.Equal(25, engine.Board.Cells.Count());
        Assert.All(engine.Board.Cells, c => Assert.Equal('A', c.Tile.Letter));
    }

    /// <summary>
    /// Seeded determinism with the aging in the stream: two identically-seeded
    /// engines over the real dictionary, driven through the same FindAnyValidSwap
    /// move script, produce identical logs — mutations included (compared through
    /// a full text projection, since record equality on list members would be
    /// reference-based).
    /// </summary>
    [Fact]
    public void TrySwap_SameSeed_IdenticalEventLogsIncludingMutations()
    {
        var trie = new DictionaryService(FindRepoFile("data", "words-10k.txt")).Trie;
        var mutationsSeen = 0;

        List<string> PlaySession()
        {
            var engine = new GameEngine(
                GameConfig.Default with { Seed = 20260818, Luck = 0, MutationMode = MutationMode.Random },
                new WordFinder(trie),
                new StandardRandom(20260818));
            var logs = new List<string>();
            for (var move = 0; move < 15; move++)
            {
                var events = engine.FindAnyValidSwap() is { } swap
                    ? engine.TrySwap(swap.A, swap.B)
                    : engine.Shuffle();
                logs.Add(DescribeLog(events));
                mutationsSeen += events.Count(e => e is TileMutated);
            }

            return logs;
        }

        var first = PlaySession();
        var second = PlaySession();

        Assert.True(mutationsSeen > 0, "the session must exercise the aging mechanic");
        Assert.Equal(first, second);
    }

    /// <summary>Full text projection of a move log — value comparison without record/list equality traps.</summary>
    private static string DescribeLog(IReadOnlyList<IEngineEvent> log) => string.Join(";", log.Select(e => e switch
    {
        SwapApplied s => $"swap({s.A.Row},{s.A.Col})x({s.B.Row},{s.B.Col})",
        SwapReverted s => $"revert({s.A.Row},{s.A.Col})x({s.B.Row},{s.B.Col})",
        WaveStarted w => $"wave{w.Index}",
        TilesRemoved r => $"removed[{string.Join(",", r.Tiles.Select(t => $"{t.TileId}:{t.Word}@{t.Pos.Row},{t.Pos.Col}"))}]",
        TilesFell f => $"fell[{string.Join(",", f.Moves.Select(m => $"{m.TileId}:{m.FromRow}>{m.ToRow}:{m.Col}"))}]",
        TilesSpawned s => $"spawned[{string.Join(",", s.Tiles.Select(t => $"{t.TileId}:{t.Letter}@{t.Row},{t.Col}"))}]",
        TileMutated m => $"mutated({m.TileId}:{m.OldLetter}>{m.NewLetter}@{m.Pos.Row},{m.Pos.Col})",
        MoveFinished f => $"finished({f.Result.Success},{f.Result.WordsFormed},{f.Result.ComboDepth},{f.Result.Score})",
        _ => e.GetType().Name,
    }));

    /// <summary>
    /// The aging feeds the cascade: row 4 reads TOOLQ when CRANE clears on row 3;
    /// the scripted wave-0 mutation turns exactly the Q at (4,4) into S —
    /// completing TOOLS, a word only the aging could assemble. The next
    /// WaveStarted follows, the combo grows, and with MaxComboWaves = 1 the
    /// mutation-fed cascade still stops at the cap.
    /// </summary>
    [Fact]
    public void TrySwap_MutationCompletingAWord_FeedsNextWaveAndStaysCapped()
    {
        var board = FromRows(
            "QQQQQ",
            "QQOQQ",
            "QROQQ",
            "CQANE",
            "TOOLQ");

        // Spawns draw 0 → Q (×5). Aging draws: eligible letter 0 (the Q's), carrier
        // 18 (the Q at (4,4) — the 19th Q row-major), new letter 1 → S.
        var engine = new GameEngine(
            GameConfig.Default with
            {
                BoardSize = 5,
                Letters = "QS",
                MinWordLength = 5,
                MaxComboWaves = 1,
                Luck = 0,
                MutationMode = MutationMode.Random,
            },
            Finder("crane", "tools"),
            new SequenceRandom(0, 0, 0, 0, 0, 0, 18, 1),
            board);

        var events = engine.TrySwap((2, 1), (3, 1)); // completes CRANE on row 3

        // Wave 0's aging is the scripted Q→S at (4,4)…
        var mutationIndex = 0;
        while (events[mutationIndex] is not TileMutated)
            mutationIndex++;
        Assert.Equal(new TileMutated(24, 'Q', 'S', new TilePos(4, 4)), events[mutationIndex]);

        // …and the very next event is the follow-up wave — started because the
        // mutated cell joined the anchors and TOOLS (row 4) appeared through it.
        var nextWave = Assert.IsType<WaveStarted>(events[mutationIndex + 1]);
        Assert.Equal(1, nextWave.Index);

        var wave1Removed = events.OfType<TilesRemoved>().ElementAt(1);
        Assert.All(wave1Removed.Tiles, t => Assert.Equal("tools", t.Word));
        Assert.Equal(
            new[] { (4, 0), (4, 1), (4, 2), (4, 3), (4, 4) },
            wave1Removed.Tiles.Select(t => (t.Pos.Row, t.Pos.Col)));

        // The mutation-fed combo is still bounded by the cap.
        var finished = Assert.IsType<MoveFinished>(events[^1]);
        Assert.True(finished.Result.Success);
        Assert.Equal(2, finished.Result.WordsFormed);
        Assert.Equal(1, finished.Result.ComboDepth);
        Assert.Equal(engine.Config.MaxComboWaves, finished.Result.ComboDepth);
        Assert.Equal(25, engine.Board.Cells.Count());
    }

    // ---- full random regression ---------------------------------------------------

    /// <summary>
    /// End-to-end soak: 200 seeded boards from the real config + words-10k trie,
    /// 50 random adjacent swaps each (plus periodic shuffles). Asserts no exceptions
    /// and, after every single move, the board invariant: N² non-null tiles whose
    /// letters all come from the configured alphabet — with the Step-18 aging
    /// active, so mutated letters must stay in the alphabet too; every wave's
    /// <see cref="TileMutated"/> must directly follow its <see cref="TilesSpawned"/>
    /// and carry a different, in-alphabet letter.
    /// </summary>
    [Fact]
    public void FullRandomRegression_200Boards_50SwapsEach_HoldsBoardInvariant()
    {
        var trie = new DictionaryService(FindRepoFile("data", "words-10k.txt")).Trie;
        var finder = new WordFinder(trie);
        var alphabet = GameConfig.Default.Letters.ToHashSet();
        var mutationsSeen = 0;

        var stopwatch = Stopwatch.StartNew();
        for (var boardIndex = 0; boardIndex < 200; boardIndex++)
        {
            var cfg = GameConfig.Default with { Seed = boardIndex, Luck = 0, MutationMode = MutationMode.Random };
            var engine = new GameEngine(cfg, finder, new StandardRandom(boardIndex));
            var pick = new StandardRandom(boardIndex * 31 + 7);

            for (var move = 0; move < 50; move++)
            {
                (int Row, int Col) a, b;
                do
                {
                    a = (pick.Next(8), pick.Next(8));
                    b = pick.Next(2) == 0 ? (a.Row, a.Col + 1) : (a.Row + 1, a.Col);
                }
                while (b.Row >= 8 || b.Col >= 8);

                var events = engine.TrySwap(a, b);

                // Every move log starts with the swap and ends with the summary.
                Assert.IsType<SwapApplied>(events[0]);
                Assert.IsType<MoveFinished>(events[^1]);

                for (var i = 1; i < events.Count; i++)
                {
                    if (events[i] is not TileMutated mutation)
                        continue;

                    Assert.IsType<TilesSpawned>(events[i - 1]); // aging follows its wave's spawns
                    Assert.Contains(mutation.NewLetter, alphabet); // and stays in the alphabet
                    Assert.NotEqual(mutation.OldLetter, mutation.NewLetter); // with a genuinely new letter
                    mutationsSeen++;
                }

                AssertBoardInvariant(engine, alphabet);
            }

            if (boardIndex % 20 == 0)
            {
                engine.Shuffle();
                AssertBoardInvariant(engine, alphabet);
                _ = engine.HasAnyValidSwap();
            }
        }

        stopwatch.Stop();
        Assert.True(stopwatch.ElapsedMilliseconds < 120_000,
            $"200 boards × 50 moves took {stopwatch.ElapsedMilliseconds} ms (budget 120 s).");
        Assert.True(mutationsSeen > 0, "the soak must exercise the aging mechanic");
    }

    private static void AssertBoardInvariant(GameEngine engine, HashSet<char> alphabet)
    {
        Assert.Equal(64, engine.Board.Cells.Count());
        Assert.All(engine.Board.Cells, c => Assert.Contains(c.Tile.Letter, alphabet));
    }

    /// <summary>
    /// Locates a repo file by walking up from the test assembly directory (bin/Debug/net8.0)
    /// to the repo root, falling back to the current working directory (same helper
    /// as <see cref="WordFinderTests"/>).
    /// </summary>
    private static string FindRepoFile(params string[] segments)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. segments]);
            if (File.Exists(candidate))
                return candidate;
        }

        var fromCwd = Path.Combine([Environment.CurrentDirectory, .. segments]);
        if (File.Exists(fromCwd))
            return fromCwd;

        throw new FileNotFoundException(
            $"Could not locate {string.Join('/', segments)} above '{AppContext.BaseDirectory}' or relative to '{Environment.CurrentDirectory}'.");
    }
}
