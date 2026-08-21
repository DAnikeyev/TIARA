using Tiara.Core;

namespace Tiara.Tests;

/// <summary>
/// Word-trail mode (branch word-trail, Step 25): path validation rules, the
/// clear/fall/spawn/aging pipeline, the solver-driven hint, and determinism.
/// </summary>
public class WordTrailEngineTests
{
    private static Board BoardFromRows(params string[] rows)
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

    // Luck 0 + classic random mutation: these tests script the legacy spawn/mutation
    // mechanics (Step 26 made smart drop + smart reroll the defaults instead).
    private static GameConfig TrailConfig(Board board, int? maxBends = null, bool allowDiagonals = true) =>
        new()
        {
            BoardSize = board.Size,
            Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
            MinWordLength = 3,
            MaxBends = maxBends,
            AllowDiagonals = allowDiagonals,
            Seed = 1,
            Luck = 0,
            MutationMode = MutationMode.Random,
        };

    private static (int Row, int Col)[] Path(params (int Row, int Col)[] cells) => cells;

    private static bool Succeeds(WordTrailEngine engine, (int Row, int Col)[] path) =>
        ((MoveFinished)engine.TryWord(path)[^1]).Result.Success;

    [Fact]
    public void ValidStraightWord_ClearsFallsSpawnsAndScores()
    {
        var board = BoardFromRows(
            "XXX",
            "XXX",
            "CAT");
        var trie = Trie.Build(new[] { "cat" });
        var engine = new WordTrailEngine(TrailConfig(board), trie, new FixedRandom(), board);

        var events = engine.TryWord(Path((2, 0), (2, 1), (2, 2)));

        var word = Assert.IsType<WordApplied>(events[0]);
        Assert.Equal("cat", word.Word);
        Assert.Equal(3, word.Path.Count);
        Assert.IsType<TilesRemoved>(events[1]);
        Assert.IsType<TilesFell>(events[2]);
        Assert.IsType<TilesSpawned>(events[3]);
        var finished = Assert.IsType<MoveFinished>(events[^1]);
        Assert.True(finished.Result.Success);
        Assert.Equal(3, engine.Score); // one point per letter

        // Board full again — the removal was repaired by fall + spawn.
        Assert.Equal(9, engine.Board.Cells.Count());
    }

    [Fact]
    public void NotAWord_IsRejected_BoardUntouched()
    {
        var board = BoardFromRows("CAT", "XXX", "XXX");
        var trie = Trie.Build(new[] { "cat" });
        var engine = new WordTrailEngine(TrailConfig(board), trie, new FixedRandom(), board);
        var before = board.Clone();

        var events = engine.TryWord(Path((1, 0), (1, 1), (1, 2))); // X X X

        var rejected = Assert.IsType<WordRejected>(events[0]);
        Assert.Equal("XXX", rejected.Letters);
        Assert.Equal(3, rejected.Path.Count);
        var finished = Assert.IsType<MoveFinished>(events[^1]);
        Assert.False(finished.Result.Success);
        Assert.Equal(0, engine.Score);
        Assert.True(engine.Board.EqualsContent(before));
    }

    [Fact]
    public void DiagonalSteps_AreAllowed_OrRejectedPerConfig()
    {
        var board = BoardFromRows(
            "CXX",
            "XAX",
            "XXT"); // C(0,0) → A(1,1) → T(2,2): every step diagonal
        var trie = Trie.Build(new[] { "cat" });

        var withDiagonals = new WordTrailEngine(TrailConfig(board), trie, new FixedRandom(), board);
        Assert.True(Succeeds(withDiagonals, Path((0, 0), (1, 1), (2, 2))));

        var orthogonalOnly = new WordTrailEngine(
            TrailConfig(board, allowDiagonals: false), trie, new FixedRandom(), board);
        Assert.False(Succeeds(orthogonalOnly, Path((0, 0), (1, 1), (2, 2))));
    }

    [Fact]
    public void BendLimit_StraightOneAndUnlimited()
    {
        // One bend: S→T right, T→O→N down.
        var board = BoardFromRows(
            "STXX",
            "XOXX",
            "XNXX",
            "XXXX");
        var trieSton = Trie.Build(new[] { "ston" });

        var oneBend = new WordTrailEngine(TrailConfig(board, maxBends: 1), trieSton, new FixedRandom(), board);
        Assert.True(Succeeds(oneBend, Path((0, 0), (0, 1), (1, 1), (2, 1))));

        var straightOnly = new WordTrailEngine(TrailConfig(board, maxBends: 0), trieSton, new FixedRandom(), board);
        Assert.False(Succeeds(straightOnly, Path((0, 0), (0, 1), (1, 1), (2, 1))));

        // Two bends: S→T right, T→O→N down, N→E right.
        var board3 = BoardFromRows(
            "STXX",
            "XOXX",
            "XNEX",
            "XXXX");
        var trieStone = Trie.Build(new[] { "stone" });
        var path3 = Path((0, 0), (0, 1), (1, 1), (2, 1), (2, 2));

        var unlimited = new WordTrailEngine(TrailConfig(board3, maxBends: null), trieStone, new FixedRandom(), board3);
        Assert.True(Succeeds(unlimited, path3));

        var limited = new WordTrailEngine(TrailConfig(board3, maxBends: 1), trieStone, new FixedRandom(), board3);
        Assert.False(Succeeds(limited, path3));
    }

    [Fact]
    public void RevisitedCell_AndNonAdjacentStep_AreRejected()
    {
        var board = BoardFromRows("CAT", "XXX", "XXX");
        var trie = Trie.Build(new[] { "cat" });
        var engine = new WordTrailEngine(TrailConfig(board), trie, new FixedRandom(), board);

        // Step back onto the A (adjacent to T, but already visited).
        Assert.False(Succeeds(engine, Path((0, 0), (0, 1), (0, 2), (0, 1))));

        // Jump: C(0,0) straight to T(0,2) — not adjacent.
        Assert.False(Succeeds(engine, Path((0, 0), (0, 2), (0, 1))));
    }

    [Fact]
    public void WordShorterThanMinLength_IsRejected()
    {
        var board = BoardFromRows("CAT", "XXX", "XXX");
        var trie = Trie.Build(new[] { "cat" });
        var config = TrailConfig(board) with { MinWordLength = 5 };
        var engine = new WordTrailEngine(config, trie, new FixedRandom(), board);

        Assert.False(Succeeds(engine, Path((0, 0), (0, 1), (0, 2))));
    }

    [Fact]
    public void PrefixThatIsNotAWord_IsRejected()
    {
        var board = BoardFromRows("CAR", "XXX", "XXX"); // "car" is only a prefix of "cart"
        var trie = Trie.Build(new[] { "cart" });
        var engine = new WordTrailEngine(TrailConfig(board), trie, new FixedRandom(), board);

        Assert.False(Succeeds(engine, Path((0, 0), (0, 1), (0, 2))));
    }

    [Fact]
    public void MutationFiresOncePerClearedWord_OrNeverWithoutEligibleLetters()
    {
        var trie = Trie.Build(new[] { "cat" });

        // All letters distinct at start; the cycling rng spawns A/B/C (one each) into
        // the cleared cells, so afterwards nothing occurs more than twice → no mutation.
        var distinct = BoardFromRows("CAT", "XYZ", "QWJ");
        var engine = new WordTrailEngine(TrailConfig(distinct), trie, new CyclingRandom(), distinct);
        var events = engine.TryWord(Path((0, 0), (0, 1), (0, 2)));
        Assert.DoesNotContain(events, e => e is TileMutated);

        // Letter-heavy board: exactly one mutation per cleared word.
        var heavy = BoardFromRows("CAT", "AAA", "TTT");
        var engine2 = new WordTrailEngine(TrailConfig(heavy), trie, new FixedRandom(), heavy);
        var events2 = engine2.TryWord(Path((0, 0), (0, 1), (0, 2)));
        Assert.Single(events2.OfType<TileMutated>());
    }

    [Fact]
    public void FindAnyWord_FindsTraceableWord_RespectsDiagonalSetting()
    {
        var diagonal = BoardFromRows(
            "CXX",
            "XAX",
            "XXT"); // C(0,0) → A(1,1) → T(2,2)
        var trie = Trie.Build(new[] { "cat" });

        var solver = new WordTrailEngine(TrailConfig(diagonal), trie, new FixedRandom(), diagonal);
        var found = solver.FindAnyWord();
        Assert.NotNull(found);
        Assert.Equal("cat", found!.Word);
        Assert.Equal(new[] { new TilePos(0, 0), new TilePos(1, 1), new TilePos(2, 2) }, found.Path);

        var orthogonal = new WordTrailEngine(
            TrailConfig(diagonal, allowDiagonals: false), trie, new FixedRandom(), diagonal);
        Assert.Null(orthogonal.FindAnyWord());
    }

    [Fact]
    public void FindAnyWord_BendLimitAppliesToHints()
    {
        // "stone" needs two bends; with maxBends 1 the board is dead for that word,
        // but a straight "ston"... is not in the trie → dead overall.
        var board = BoardFromRows(
            "STXX",
            "XOXX",
            "XNEX",
            "XXXX");
        var trie = Trie.Build(new[] { "stone" });

        var limited = new WordTrailEngine(TrailConfig(board, maxBends: 1), trie, new FixedRandom(), board);
        Assert.Null(limited.FindAnyWord());

        var unlimited = new WordTrailEngine(TrailConfig(board, maxBends: null), trie, new FixedRandom(), board);
        Assert.NotNull(unlimited.FindAnyWord());
    }

    [Fact]
    public void FindAnyWord_DeadBoard_ReturnsNull()
    {
        var board = BoardFromRows("QQQ", "QQQ", "QQQ"); // no q-words in the trie
        var trie = Trie.Build(new[] { "cat" });
        var engine = new WordTrailEngine(TrailConfig(board), trie, new FixedRandom(), board);

        Assert.Null(engine.FindAnyWord());
        Assert.False(engine.HasAnyWord());
    }

    [Fact]
    public void Constructor_GeneratesBoardWithAtLeastOneWord()
    {
        var trie = Trie.Build(new[] { "cat" });
        var config = new GameConfig
        {
            BoardSize = 4,
            Letters = "CATXYZ",
            MinWordLength = 3,
            MaxBends = null,
            Seed = 42,
        };

        var engine = new WordTrailEngine(config, trie, new StandardRandom(42));
        Assert.True(engine.HasAnyWord());
        Assert.True(engine.GenerationAttemptsUsed >= 1);
    }

    [Fact]
    public void SameSeed_SameBoardsAndEvents()
    {
        var trie = Trie.Build(new[] { "cat", "act", "tac" });
        var config = new GameConfig
        {
            BoardSize = 4,
            Letters = "CAT",
            MinWordLength = 3,
            MaxBends = null,
            Seed = 7,
        };

        var first = new WordTrailEngine(config, trie, new StandardRandom(7));
        var second = new WordTrailEngine(config, trie, new StandardRandom(7));
        Assert.True(first.Board.EqualsContent(second.Board));

        var word = first.FindAnyWord()!;
        var cells = word.Path.Select(p => (p.Row, p.Col)).ToList();
        var logA = first.TryWord(cells);
        var logB = second.TryWord(cells);
        Assert.Equal(logA.Count, logB.Count);
        Assert.Equal(word.Word, ((WordApplied)logB[0]).Word);
    }

    /// <summary>Deterministic rng: always the first candidate (index 0 / first letter).</summary>
    private sealed class FixedRandom : IRandom
    {
        public int Next(int maxValue) => 0;
    }

    /// <summary>Deterministic rng: cycles 0, 1, 2, 0, … — spawn letters spread out.</summary>
    private sealed class CyclingRandom : IRandom
    {
        private int _next;

        public int Next(int maxValue) => _next++ % Math.Max(1, maxValue);
    }
}
