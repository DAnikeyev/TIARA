using Tiara.Core;

namespace Tiara.Tests;

/// <summary>
/// Smart drop (Step 26): the letter bag, the n-gram filler model, the planner's
/// spawn/seeding/reroll behavior across the luck range, engine integration
/// (live luck, mutation modes, seeded starts) and seeded determinism.
/// </summary>
public class SmartDropTests
{
    // ---- letter bag ------------------------------------------------------------

    [Fact]
    public void LetterBag_DrawsFollowWeightSlots()
    {
        var bag = new LetterBag("AAB");
        var rng = new StandardRandom(7);
        var a = 0;
        for (var i = 0; i < 30_000; i++)
        {
            if (bag.Draw(rng) == 'A')
                a++;
        }

        // 2/3 of the slots are A; allow generous statistical slack.
        Assert.InRange(a / 30_000.0, 0.62, 0.71);
    }

    [Fact]
    public void LetterBag_DefaultDampsRareLetters()
    {
        var bag = new LetterBag(LetterBag.DefaultLetters);

        foreach (var rare in new[] { 'Q', 'J', 'Z', 'X' })
        {
            Assert.InRange(bag.ProbabilityOf(rare), 0.0001, 0.005);
            Assert.True(bag.Contains(rare), $"{rare} should still appear occasionally");
        }

        // Vowels land at the playability anchor (~40 %), E well above 10 %.
        Assert.True(bag.ProbabilityOf('E') > 0.10);
        var vowels = "AEIOU".Sum(bag.ProbabilityOf);
        Assert.InRange(vowels, 0.37, 0.44);

        // The config default is the same bag (the committed default JSON matches it
        // through ConfigTests.Load_CommittedDefaultFile_MatchesDefaults).
        Assert.Equal(LetterBag.DefaultLetters, GameConfig.Default.Letters);
    }

    [Fact]
    public void LetterBag_RejectsInvalidInput()
    {
        Assert.Throws<ArgumentException>(() => new LetterBag(""));
        Assert.Throws<ArgumentException>(() => new LetterBag("ab1"));
    }

    // ---- n-gram model ----------------------------------------------------------

    [Fact]
    public void NGram_PairScoreOrdersSensibly()
    {
        var model = NGramModel.Build(new[] { "quack", "queen", "quick", "cat", "can" });

        Assert.True(model.PairScore('Q', 'U') > model.PairScore('Q', 'Z'));
        Assert.True(model.PairScore('A', 'N') > model.PairScore('A', 'Q'));

        // Smoothing: unseen pairs still score finite (low) values.
        var unseen = model.PairScore('Z', 'Q');
        Assert.True(double.IsFinite(unseen));
        Assert.True(unseen < model.PairScore('Q', 'U'));
    }

    [Fact]
    public void NGram_ContextScorePrefersLikelyNeighbours()
    {
        var model = NGramModel.Build(new[] { "cat", "cap", "car", "cot", "can" });

        Span<char> withT = stackalloc char[8];
        withT[0] = 'T'; // up neighbour is T (orthogonal slot 0)
        var vowel = model.ContextScore('A', withT);
        var odd = model.ContextScore('X', withT);
        Assert.True(vowel > odd);
    }

    // ---- planner: spawn refill -------------------------------------------------

    [Fact]
    public void PlanSpawn_LuckZero_MatchesLegacyBagDraws()
    {
        var board = new Board(3);
        for (var row = 1; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
                board[row, col] = new Tile(row * 3 + col, 'T');
        }

        var letters = "ABCD";
        var bag = new LetterBag(letters);
        var planner = new SmartDropPlanner(Trie.Build(new[] { "cat" }));
        var rngA = new StandardRandom(42);
        var rngB = new StandardRandom(42);

        var plan = planner.PlanSpawn(board, new DropContext(rngA, 0, 3, true, null, bag));

        // Hole set: the whole top row, in column-major order.
        Assert.Equal(3, plan.Count);
        var expected = new[] { (0, 0), (0, 1), (0, 2) };
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(expected[i].Item1, plan[i].Row);
            Assert.Equal(expected[i].Item2, plan[i].Col);
            Assert.Equal(letters[rngB.Next(letters.Length)], plan[i].Letter);
        }
    }

    [Fact]
    public void PlanSpawn_HighLuck_PlacesLongFindableWord()
    {
        var trie = Trie.Build(new[]
        {
            "strong", "stone", "store", "sword", "reason", "person", "master",
            "planet", "stream", "growth", "castle", "golden", "silver", "amber",
            "crane", "trace", "score", "scope", "slope", "snare", "share",
        });
        var planner = new SmartDropPlanner(trie);
        var bag = new LetterBag(LetterBag.DefaultLetters);

        // 4×4 board: two bottom rows fixed letters, the two top rows are holes.
        var board = new Board(4);
        var id = 0;
        for (var row = 2; row < 4; row++)
        {
            for (var col = 0; col < 4; col++)
                board[row, col] = new Tile(id++, bag.Draw(new StandardRandom(100 + id)));
        }

        board.NextTileId = id;
        var ctx = new DropContext(new StandardRandom(2026), 1.0, 5, true, null, bag);
        var plan = planner.PlanSpawn(board, ctx);

        Assert.Equal(8, plan.Count); // every hole gets exactly one letter
        foreach (var planned in plan)
            board[planned.Row, planned.Col] = new Tile(id++, planned.Letter);

        // The refill is generous: a word of 6+ letters must be traceable under the
        // trail rules (unlimited bends, diagonals) through at least one fresh cell.
        var longest = LongestWordLength(board, trie, maxBends: null, allowDiagonals: true);
        Assert.True(longest >= 6, $"expected a 6+ letter word after a luck-1 refill, longest was {longest}");
    }

    [Fact]
    public void PlanSpawn_RespectsStraightOnlyRules()
    {
        var trie = Trie.Build(new[] { "reason", "stone", "stream", "master", "planet", "growth" });
        var planner = new SmartDropPlanner(trie);
        var bag = new LetterBag(LetterBag.DefaultLetters);

        // 6×6, straight-only + orthogonal rules: a vertical column reading R-E-A-S
        // bottom-up (top-down letters S,A,E,R) leaves O and N as the two top holes
        // (the gravity shape), so a straight 6-letter template genuinely exists for
        // the planner to find and fill.
        var board = new Board(6);
        var id = 0;
        var rng = new StandardRandom(55);
        var column = "SAER";
        for (var row = 0; row < 6; row++)
        {
            for (var col = 0; col < 6; col++)
            {
                char letter = col == 1 && row >= 2 ? column[row - 2] : bag.Draw(rng);
                board[row, col] = new Tile(id++, letter);
            }
        }

        board[0, 1] = null; // O and N read up into the two top holes
        board[1, 1] = null;
        board[0, 4] = null;
        board.NextTileId = id;

        var ctx = new DropContext(new StandardRandom(31), 1.0, 5, false, 0, bag); // straight, orthogonal only
        foreach (var planned in planner.PlanSpawn(board, ctx))
            board[planned.Row, planned.Col] = new Tile(id++, planned.Letter);

        // Whatever was placed is findable under the same straight-only rules…
        var straight = LongestWordLength(board, trie, maxBends: 0, allowDiagonals: false);
        // …and the same board under freer rules finds at least as much.
        var free = LongestWordLength(board, trie, maxBends: null, allowDiagonals: true);
        Assert.True(straight >= 5, $"straight-only rules should still surface a word, longest was {straight}");
        Assert.True(free >= straight);
    }

    [Fact]
    public void PlanSpawn_LeavesBoardUntouched()
    {
        var board = new Board(3);
        for (var row = 1; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
                board[row, col] = new Tile(row * 3 + col, 'T');
        }

        var before = board.Clone();
        var planner = new SmartDropPlanner(Trie.Build(new[] { "cat" }));
        planner.PlanSpawn(board, new DropContext(new StandardRandom(9), 1.0, 3, true, null, new LetterBag("ABC")));

        Assert.True(before.EqualsContent(board));
    }

    [Fact]
    public void PlanSpawn_RepeatPenalty_VariesTheVocabulary()
    {
        var trie = Trie.Build(new[]
        {
            "strong", "stone", "store", "sword", "reason", "person", "master",
            "planet", "stream", "growth", "castle", "golden", "silver",
            "crane", "trace", "score", "scope", "slope", "snare", "share",
            "brand", "grand", "plant", "point", "print", "stand",
        });
        var planner = new SmartDropPlanner(trie);
        var bag = new LetterBag(LetterBag.DefaultLetters);
        var rng = new StandardRandom(77);
        var longestWords = new HashSet<string>();

        for (var round = 0; round < 6; round++)
        {
            var board = new Board(4);
            var id = 0;
            for (var row = 2; row < 4; row++)
            {
                for (var col = 0; col < 4; col++)
                    board[row, col] = new Tile(id++, bag.Draw(rng));
            }

            board.NextTileId = id;
            foreach (var planned in planner.PlanSpawn(board, new DropContext(rng, 1.0, 5, true, null, bag)))
                board[planned.Row, planned.Col] = new Tile(id++, planned.Letter);

            if (LongestWord(board, trie, null, true) is { } word)
                longestWords.Add(word);
        }

        // The anti-repetition penalty keeps the planner from placing the same word
        // over and over: six generous refills must produce variety.
        Assert.True(longestWords.Count >= 3, $"expected variety, saw: {string.Join(", ", longestWords)}");
    }

    // ---- planner: initial-board seeding ----------------------------------------

    [Fact]
    public void PlanBoardLetters_LuckZero_IsPureBagRowMajor()
    {
        var planner = new SmartDropPlanner(Trie.Build(new[] { "cat" }));
        var letters = "ABCD";
        var bag = new LetterBag(letters);
        var rngA = new StandardRandom(5);
        var rngB = new StandardRandom(5);

        var grid = planner.PlanBoardLetters(3, new DropContext(rngA, 0, 3, true, null, bag));

        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
                Assert.Equal(letters[rngB.Next(letters.Length)], grid[row, col]);
        }
    }

    [Fact]
    public void PlanBoardLetters_HighLuck_SeedsLongWordsOn4x4()
    {
        var trie = new DictionaryService(FindRepoFile("data", "words-10k.txt")).Trie;
        var planner = new SmartDropPlanner(trie);
        var bag = new LetterBag(LetterBag.DefaultLetters);

        var best = 0;
        for (var seed = 1; seed <= 5; seed++)
        {
            var grid = planner.PlanBoardLetters(4, new DropContext(new StandardRandom(seed), 1.0, 5, true, null, bag));
            var board = new Board(4);
            var id = 0;
            for (var row = 0; row < 4; row++)
            {
                for (var col = 0; col < 4; col++)
                    board[row, col] = new Tile(id++, grid[row, col]);
            }

            board.NextTileId = id;
            best = Math.Max(best, LongestWordLength(board, trie, null, true));
        }

        // Luck 1 on a 4×4 board: the seeded start hosts 6+ (typically 8+) letter words.
        Assert.True(best >= 6, $"seeded 4x4 boards should host a 6+ letter word, best was {best}");
    }

    // ---- planner: bottom-row reroll ---------------------------------------------

    [Fact]
    public void PlanBottomRowReroll_CompletesTheMissingLetter()
    {
        // STRON_ reading S→T→R→O→N down the right side, with the missing G's only
        // legal cell on the bottom row holding X: the smart reroll must turn that
        // X into G.
        var board = BoardFromRows(
            "STR",
            "QQO",
            "QXN");
        var trie = Trie.Build(new[] { "strong" });
        var planner = new SmartDropPlanner(trie);
        var bag = new LetterBag("ABCDEFGHIJKLMNOPQRSTUVWXYZ");

        var reroll = planner.PlanBottomRowReroll(
            board, new DropContext(new StandardRandom(3), 1.0, 3, true, null, bag));

        Assert.NotNull(reroll);
        Assert.Equal((2, 1, 'G'), (reroll!.Value.Row, reroll.Value.Col, reroll.Value.Letter));
    }

    [Fact]
    public void PlanBottomRowReroll_RefusesToBreakAWordForNothing()
    {
        // STRONG fully on the board (G mid-bottom-row): the reroll must leave a
        // board that still hosts it — whatever cell it picks, STRONG survives.
        var board = BoardFromRows(
            "STR",
            "QQO",
            "QGN");
        var trie = Trie.Build(new[] { "strong" });
        var planner = new SmartDropPlanner(trie);
        var bag = new LetterBag("ABCDEFGHIJKLMNOPQRSTUVWXYZ");

        var reroll = planner.PlanBottomRowReroll(
            board, new DropContext(new StandardRandom(3), 1.0, 3, true, null, bag));

        Assert.NotNull(reroll);
        board[reroll!.Value.Row, reroll.Value.Col] = new Tile(99, reroll.Value.Letter);
        Assert.Equal("strong", LongestWord(board, trie, null, true));
    }

    // ---- engine integration ------------------------------------------------------

    [Fact]
    public void TrailEngine_HighLuck_KeepsBoardPlayableAfterClears()
    {
        var trie = new DictionaryService(FindRepoFile("data", "words-10k.txt")).Trie;
        var config = GameConfig.Default with
        {
            BoardSize = 4,
            MinWordLength = 5,
            Seed = 99,
            Luck = 1.0,
            MutationMode = MutationMode.None,
        };
        var engine = new WordTrailEngine(config, trie, new StandardRandom(99));

        // Seeded start is playable without any regeneration retry…
        Assert.True(engine.GenerationAttemptsUsed <= 2);
        Assert.True(engine.HasAnyWord());

        // …and stays playable across plays: every cleared word is replaced by a
        // generous refill (with the reroll mutation off, so this is pure drop luck).
        for (var move = 0; move < 5; move++)
        {
            var hint = engine.FindAnyWord();
            Assert.NotNull(hint);
            var events = engine.TryWord(hint!.Path.Select(p => (p.Row, p.Col)).ToList());
            Assert.True(((MoveFinished)events[^1]).Result.Success);
            Assert.True(engine.HasAnyWord(), $"board dead after move {move}");
        }
    }

    [Fact]
    public void TrailEngine_LiveLuckAdjustsSpawnsWithoutRestart()
    {
        var trie = new DictionaryService(FindRepoFile("data", "words-10k.txt")).Trie;
        var config = GameConfig.Default with
        {
            BoardSize = 4,
            MinWordLength = 5,
            Seed = 4,
            Luck = 0.0,
            MutationMode = MutationMode.None,
        };
        var engine = new WordTrailEngine(config, trie, new StandardRandom(4));

        Assert.Equal(0.0, engine.Luck);
        engine.Luck = 1.0; // the slider write: mid-game, no restart, no recomposition
        Assert.Equal(1.0, engine.Luck);

        var hint = engine.FindAnyWord();
        Assert.NotNull(hint);
        var events = engine.TryWord(hint!.Path.Select(p => (p.Row, p.Col)).ToList());
        Assert.True(((MoveFinished)events[^1]).Result.Success);

        // The luck-1 refill keeps the 4×4 board playable.
        Assert.True(engine.HasAnyWord());
    }

    [Fact]
    public void TrailEngine_MutationNone_ProducesNoEvents()
    {
        var board = BoardFromRows(
            "XXX",
            "XXX",
            "CAT");
        var trie = Trie.Build(new[] { "cat" });
        var config = TrailConfig(board) with { MutationMode = MutationMode.None };
        var engine = new WordTrailEngine(config, trie, new FixedRandom(), board);

        var events = engine.TryWord(new List<(int, int)> { (2, 0), (2, 1), (2, 2) });

        Assert.DoesNotContain(events, e => e is TileMutated);
    }

    [Fact]
    public void TrailEngine_MutationSmart_RerollsABottomRowLetter()
    {
        var board = BoardFromRows(
            "XXX",
            "XXX",
            "CAT");
        var trie = Trie.Build(new[] { "cat" });
        var config = TrailConfig(board) with { MutationMode = MutationMode.SmartBottomRow, Luck = 0 };
        var engine = new WordTrailEngine(config, trie, new StandardRandom(11), board);

        var events = engine.TryWord(new List<(int, int)> { (2, 0), (2, 1), (2, 2) });

        // Board full ⇒ bottom row full ⇒ the reroll always has a candidate.
        var mutation = Assert.IsType<TileMutated>(events.Single(e => e is TileMutated));
        Assert.Equal(2, mutation.Pos.Row); // bottom row only
        Assert.NotEqual(mutation.OldLetter, mutation.NewLetter);
    }

    [Fact]
    public void TrailEngine_SeededGameIsReproducibleAtFullLuck()
    {
        var trie = new DictionaryService(FindRepoFile("data", "words-10k.txt")).Trie;
        var config = GameConfig.Default with
        {
            BoardSize = 5,
            MinWordLength = 5,
            Seed = 21,
            Luck = 1.0,
            MutationMode = MutationMode.SmartBottomRow,
        };

        var engineA = new WordTrailEngine(config, trie, new StandardRandom(21));
        var engineB = new WordTrailEngine(config, trie, new StandardRandom(21));
        Assert.True(engineA.Board.EqualsContent(engineB.Board));

        for (var move = 0; move < 5; move++)
        {
            var path = engineA.FindAnyWord()!.Path.Select(p => (p.Row, p.Col)).ToList();
            engineA.TryWord(path);
            engineB.TryWord(path);
            Assert.True(engineA.Board.EqualsContent(engineB.Board), $"boards diverged after move {move}");
        }
    }

    [Fact]
    public void SwapEngine_HighLuck_RefillsThroughComboAnchors()
    {
        var trie = new DictionaryService(FindRepoFile("data", "words-10k.txt")).Trie;
        var config = GameConfig.Default with
        {
            BoardSize = 5,
            MinWordLength = 5,
            Seed = 6,
            Luck = 1.0,
            MutationMode = MutationMode.None,
        };
        var engine = new GameEngine(config, new WordFinder(trie), new StandardRandom(6));

        // The seeded start already hosts a valid swap (that is the generator's
        // contract; seeding just makes it succeed on the first draw).
        Assert.True(engine.HasAnyValidSwap());

        var hint = engine.FindAnyValidSwap();
        Assert.NotNull(hint);
        var events = engine.TrySwap(hint!.Value.A, hint.Value.B);
        Assert.True(((MoveFinished)events[^1]).Result.Success);
        Assert.True(engine.HasAnyValidSwap());
    }

    // ---- config -------------------------------------------------------------------

    [Fact]
    public void Config_LuckOutOfRangeThrows()
    {
        Assert.Throws<ConfigException>(() => (GameConfig.Default with { Luck = 1.5 }).Validate());
        Assert.Throws<ConfigException>(() => (GameConfig.Default with { Luck = -0.01 }).Validate());
        (GameConfig.Default with { Luck = 0 }).Validate();
        (GameConfig.Default with { Luck = 1 }).Validate();
    }

    [Fact]
    public void Config_RoundTripsLuckAndMutationMode()
    {
        var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        var config = GameConfig.Default with { Luck = 0.85, MutationMode = MutationMode.Random };

        ConfigStore.Save(config, path);
        var loaded = ConfigStore.Load(path);

        Assert.Equal(0.85, loaded.Luck);
        Assert.Equal(MutationMode.Random, loaded.MutationMode);

        // Mutation mode round-trips as a readable camelCase string.
        var json = File.ReadAllText(path);
        Assert.Contains("\"mutationMode\": \"random\"", json);
    }

    // ---- helpers --------------------------------------------------------------------

    private static GameConfig TrailConfig(Board board) =>
        new()
        {
            BoardSize = board.Size,
            Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
            MinWordLength = 3,
            Seed = 1,
            Luck = 0,
            MutationMode = MutationMode.Random,
        };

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

    private static string FindRepoFile(params string[] segments)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. segments]);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException($"Could not locate {string.Join('/', segments)} above '{AppContext.BaseDirectory}'.");
    }

    private static string? LongestWord(Board board, Trie trie, int? maxBends, bool allowDiagonals)
    {
        var (word, _) = LongestWordWithEnd(board, trie, maxBends, allowDiagonals);
        return word;
    }

    private static int LongestWordLength(Board board, Trie trie, int? maxBends, bool allowDiagonals) =>
        LongestWordWithEnd(board, trie, maxBends, allowDiagonals).Word?.Length ?? 0;

    /// <summary>
    /// Test-side exhaustive solver (Boggle-style DFS honoring the bend/diagonal
    /// rules) returning the longest word on the board — the planner quality oracle.
    /// </summary>
    private static (string? Word, (int Row, int Col)? End) LongestWordWithEnd(
        Board board, Trie trie, int? maxBends, bool allowDiagonals)
    {
        string? best = null;
        var visited = new bool[board.Size, board.Size];
        var letters = new char[board.Size * board.Size];

        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
            {
                if (board[row, col] is not { } tile || !trie.TryWalk(trie.Root, tile.Letter, out var start))
                    continue;

                visited[row, col] = true;
                letters[0] = char.ToLowerInvariant(tile.Letter);
                Solve(row, col, start!, 1, null, null, 0);
                visited[row, col] = false;
            }
        }

        return (best, null);

        void Solve(int row, int col, TrieNode node, int depth, int? dirRow, int? dirCol, int bends)
        {
            if (node.IsWord && depth >= 3 && (best is null || depth > best.Length))
                best = new string(letters, 0, depth);

            if (depth >= trie.MaxDepth)
                return;

            for (var dr = -1; dr <= 1; dr++)
            {
                for (var dc = -1; dc <= 1; dc++)
                {
                    if (dr == 0 && dc == 0)
                        continue;
                    if (!allowDiagonals && dr != 0 && dc != 0)
                        continue;

                    var (r, c) = (row + dr, col + dc);
                    if (r < 0 || r >= board.Size || c < 0 || c >= board.Size || visited[r, c])
                        continue;

                    if (board[r, c] is not { } tile || !trie.TryWalk(node, tile.Letter, out var next))
                        continue;

                    var stepBends = dirRow is null || dirRow == dr && dirCol == dc ? bends : bends + 1;
                    if (maxBends is int limit && stepBends > limit)
                        continue;

                    visited[r, c] = true;
                    letters[depth] = char.ToLowerInvariant(tile.Letter);
                    Solve(r, c, next!, depth + 1, dr, dc, stepBends);
                    visited[r, c] = false;
                }
            }
        }
    }

    private sealed class FixedRandom : IRandom
    {
        public int Next(int maxValue) => 0;
    }
}
