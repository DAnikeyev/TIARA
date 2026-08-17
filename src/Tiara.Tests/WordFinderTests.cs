using System.Diagnostics;
using Tiara.Core;

namespace Tiara.Tests;

public class WordFinderTests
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

    private static (int Row, int Col)[] Anchors(params (int Row, int Col)[] cells) => cells;

    // ---- straight words ---------------------------------------------------

    [Fact]
    public void FindsStraightHorizontalWordWithExactPath()
    {
        var board = FromRows(
            "XXXXX",
            "CRANE",
            "XXXXX",
            "XXXXX",
            "XXXXX");
        var finder = Finder("crane");

        var found = finder.FindWords(board, Anchors((1, 0)), 4);

        var word = Assert.Single(found);
        Assert.Equal("crane", word.Word);
        Assert.Equal(new[] { (1, 0), (1, 1), (1, 2), (1, 3), (1, 4) }, word.Path);
    }

    [Fact]
    public void FindsStraightVerticalWordWithExactPath()
    {
        var board = FromRows(
            "XXCXX",
            "XXRXX",
            "XXAXX",
            "XXNXX",
            "XXEXX");
        var finder = Finder("crane");

        var found = finder.FindWords(board, Anchors((0, 2)), 4);

        var word = Assert.Single(found);
        Assert.Equal("crane", word.Word);
        Assert.Equal(new[] { (0, 2), (1, 2), (2, 2), (3, 2), (4, 2) }, word.Path);
    }

    [Fact]
    public void FindsWordsOnBothDiagonals()
    {
        // CRANE runs down-right from (0,0); TORCH runs down-left from (0,5).
        var board = FromRows(
            "CXXXXT",
            "XRXXOX",
            "XXARXX",
            "XXCNXX",
            "XHXXEX",
            "XXXXXX");
        var finder = Finder("crane", "torch");

        var found = finder.FindWords(board, Anchors((0, 0), (0, 5)), 5);

        Assert.Equal(2, found.Count);
        var crane = Assert.Single(found, w => w.Word == "crane");
        Assert.Equal(new[] { (0, 0), (1, 1), (2, 2), (3, 3), (4, 4) }, crane.Path);
        var torch = Assert.Single(found, w => w.Word == "torch");
        Assert.Equal(new[] { (0, 5), (1, 4), (2, 3), (3, 2), (4, 1) }, torch.Path);
    }

    // ---- bent words -------------------------------------------------------

    [Fact]
    public void FindsLShapedWordWithOneBend()
    {
        // C-R-A run right along row 0, then one 90° bend down through N and E.
        var board = FromRows(
            "CRAXX",
            "XXNXX",
            "XXEXX",
            "XXXXX",
            "XXXXX");
        var finder = Finder("crane");

        var found = finder.FindWords(board, Anchors((0, 0)), 5);

        var word = Assert.Single(found);
        Assert.Equal("crane", word.Word);
        Assert.Equal(new[] { (0, 0), (0, 1), (0, 2), (1, 2), (2, 2) }, word.Path);
    }

    [Fact]
    public void DoesNotFindWordRequiringTwoBends()
    {
        // CRANES would need right-right, bend down, bend left — two bends: illegal.
        var board = FromRows(
            "CRAXX",
            "SENXX",
            "XXXXX",
            "XXXXX",
            "XXXXX");
        var finder = Finder("cranes");
        var wordCells = Anchors((0, 0), (0, 1), (0, 2), (1, 2), (1, 1), (1, 0));

        var found = finder.FindWords(board, wordCells, 5);

        Assert.Empty(found);
    }

    // ---- bent-path toggle (Step 23) ----------------------------------------

    [Fact]
    public void BentPathsDisabled_PrunesBendBranch_StraightWordsUnaffected()
    {
        // The L-shaped CRANE (row 0 then one bend down column 2).
        var board = FromRows(
            "CRAXX",
            "XXNXX",
            "XXEXX",
            "XXXXX",
            "XXXXX");
        var finder = Finder("crane");

        // Straight-only mode never takes the bend branch: the L-word is invisible.
        Assert.Empty(finder.FindWords(board, Anchors((0, 0)), 5, allowBentPaths: false));

        // The default (bent allowed) still finds it — the flag alone changed the answer.
        var bent = Assert.Single(finder.FindWords(board, Anchors((0, 0)), 5));
        Assert.Equal("crane", bent.Word);
        Assert.Equal(new[] { (0, 0), (0, 1), (0, 2), (1, 2), (2, 2) }, bent.Path);

        // A straight word is found identically with the flag off.
        var straight = FromRows(
            "CRANE",
            "XXXXX",
            "XXXXX",
            "XXXXX",
            "XXXXX");
        var straightWord = Assert.Single(finder.FindWords(straight, Anchors((0, 0)), 5, allowBentPaths: false));
        Assert.Equal("crane", straightWord.Word);
        Assert.Equal(new[] { (0, 0), (0, 1), (0, 2), (0, 3), (0, 4) }, straightWord.Path);
    }

    // ---- diagonal toggle (Step 24) ------------------------------------------

    [Fact]
    public void DiagonalsDisabled_StraightDiagonalWordNotFound_OrthogonalUnaffected()
    {
        // "crane" laid along the main diagonal (top-left → bottom-right).
        var diagonal = FromRows(
            "CXXXX",
            "XRXXX",
            "XXAXX",
            "XXXNX",
            "XXXXE");
        var finder = Finder("crane");

        // Orthogonal steps only: the diagonal run is invisible…
        Assert.Empty(finder.FindWords(diagonal, Anchors((0, 0)), 5, allowDiagonals: false));

        // …while the default (diagonals allowed) still finds it, and a horizontal
        // word is found identically with the flag off.
        var diagonalWord = Assert.Single(finder.FindWords(diagonal, Anchors((0, 0)), 5));
        Assert.Equal("crane", diagonalWord.Word);

        var horizontal = FromRows(
            "CRANE",
            "XXXXX",
            "XXXXX",
            "XXXXX",
            "XXXXX");
        var horizontalWord = Assert.Single(
            finder.FindWords(horizontal, Anchors((0, 0)), 5, allowDiagonals: false));
        Assert.Equal("crane", horizontalWord.Word);
    }

    [Fact]
    public void DiagonalsDisabled_BentPathMayStillBend_WithOrthogonalSegments()
    {
        // "crane" as an L: C→R→A horizontally, then A→N→E straight down (column 2) —
        // every segment orthogonal, so the bent path survives the diagonal restriction.
        var board = FromRows(
            "CRAXX",
            "XXNXX",
            "XXEXX",
            "XXXXX",
            "XXXXX");
        var finder = Finder("crane");

        var word = Assert.Single(finder.FindWords(board, Anchors((0, 0)), 5, allowDiagonals: false));
        Assert.Equal("crane", word.Word);
        Assert.Equal(new[] { (0, 0), (0, 1), (0, 2), (1, 2), (2, 2) }, word.Path);
    }

    [Fact]
    public void DiagonalsDisabled_BentPathWithDiagonalSegmentNotFound()
    {
        // "crane" with one bend into a diagonal second segment: C→R→A horizontal,
        // then A bends ↘ through N(1,3) to E(2,4). Invisible with diagonals off
        // (the bend may not step diagonally), found by default.
        var board = FromRows(
            "CRAXX",
            "XXXNX",
            "XXXXE",
            "XXXXX",
            "XXXXX");
        var finder = Finder("crane");

        Assert.Empty(finder.FindWords(board, Anchors((0, 0)), 5, allowDiagonals: false));
        Assert.Single(finder.FindWords(board, Anchors((0, 0)), 5));
    }

    // ---- dictionary / length restrictions ----------------------------------

    [Fact]
    public void WordNotInTrie_IsNotFound()
    {
        var board = FromRows(
            "XXXXX",
            "CRANE",
            "XXXXX",
            "XXXXX",
            "XXXXX");
        var finder = Finder("torch");

        Assert.Empty(finder.FindWords(board, Anchors((1, 0)), 4));
    }

    [Fact]
    public void WordShorterThanMinLength_IsNotFound()
    {
        var board = FromRows(
            "XXXXX",
            "CRANE",
            "XXXXX",
            "XXXXX",
            "XXXXX");
        var finder = Finder("crane");

        Assert.Empty(finder.FindWords(board, Anchors((1, 0)), 6));
    }

    [Fact]
    public void WordEndingMidExtension_IsStillFound()
    {
        // Both CRANE and CRANES live in the trie along the same run; the shorter
        // word must be recorded even though the DFS keeps extending past its end.
        var board = FromRows(
            "CRANES",
            "XXXXXX",
            "XXXXXX",
            "XXXXXX",
            "XXXXXX",
            "XXXXXX");
        var finder = Finder("crane", "cranes");

        var found = finder.FindWords(board, Anchors((0, 0)), 5);

        Assert.Equal(2, found.Count);
        var crane = Assert.Single(found, w => w.Word == "crane");
        Assert.Equal(new[] { (0, 0), (0, 1), (0, 2), (0, 3), (0, 4) }, crane.Path);
        var cranes = Assert.Single(found, w => w.Word == "cranes");
        Assert.Equal(new[] { (0, 0), (0, 1), (0, 2), (0, 3), (0, 4), (0, 5) }, cranes.Path);
    }

    // ---- anchor restriction -------------------------------------------------

    [Fact]
    public void AnchorRestriction_ExcludesWordsFarFromTheAnchor()
    {
        var board = FromRows(
            "CRANE",
            "XXXXX",
            "XXXXX",
            "XXXXX",
            "TORCH");
        var finder = Finder("crane", "torch");

        var found = finder.FindWords(board, Anchors((4, 2)), 5);

        var word = Assert.Single(found);
        Assert.Equal("torch", word.Word); // crane's path never touches the anchor
    }

    [Fact]
    public void AnchorMidWord_IsFoundViaBackwardsExtension()
    {
        // The anchor sits on the 3rd letter (A), so the DFS must pick up the start
        // two cells before the anchor, not only at the anchor itself.
        var board = FromRows(
            "XXXXX",
            "XXXXX",
            "CRANE",
            "XXXXX",
            "XXXXX");
        var finder = Finder("crane");

        var found = finder.FindWords(board, Anchors((2, 2)), 5);

        var word = Assert.Single(found);
        Assert.Equal("crane", word.Word);
        Assert.Equal(new[] { (2, 0), (2, 1), (2, 2), (2, 3), (2, 4) }, word.Path);
    }

    // ---- Step 21: start bounding (far starts pruned, contract intact) ---------

    /// <summary>
    /// The start-bounding rule (a recorded word's anchor lies within maxDepth-1
    /// king-moves of the start) must never drop a word at its exact boundary: here
    /// the anchor is the word's LAST cell, the word is the trie's longest, and the
    /// start sits exactly maxDepth-1 cells away.
    /// </summary>
    [Fact]
    public void StartBounding_AnchorAtFarEndOfLongestWord_StillFound()
    {
        var board = FromRows(
            "TORCHES",
            "XXXXXXX",
            "XXXXXXX",
            "XXXXXXX",
            "XXXXXXX",
            "XXXXXXX",
            "XXXXXXX");
        var finder = Finder("torch", "torches"); // maxDepth = 7

        // (0,0) → (0,6): Chebyshev distance exactly 6 = maxDepth - 1 — allowed.
        // "torch" is anchored at its own last cell (0,4), so both words qualify.
        var found = finder.FindWords(board, Anchors((0, 4), (0, 6)), 5);

        Assert.Equal(2, found.Count);
        Assert.Contains(found, w => w.Word == "torch");
        Assert.Contains(found, w => w.Word == "torches");
    }

    /// <summary>
    /// On a big board the bound actually prunes (far starts skipped before any trie
    /// walking), yet every anchor-covering word survives — one word at each corner,
    /// anchored in place, plus the shuffle shape (every cell an anchor).
    /// </summary>
    [Fact]
    public void StartBounding_BigBoard_FarCornerWordsAllFound()
    {
        var rows = new string[20];
        Array.Fill(rows, new string('X', 20));
        var top = rows[0].ToCharArray();
        "CRANES".CopyTo(0, top, 1, 6); // (0,1)..(0,6)
        rows[0] = new string(top);
        var bottom = rows[19].ToCharArray();
        "TORCHS".CopyTo(0, bottom, 13, 6); // (19,13)..(19,18)
        rows[19] = new string(bottom);

        var board = FromRows(rows);
        var finder = Finder("cranes", "torchs");

        // One search per word with its own anchor — the swap-like shape.
        var cranes = finder.FindWords(board, Anchors((0, 3)), 5);
        var torchs = finder.FindWords(board, Anchors((19, 15)), 5);

        var word = Assert.Single(cranes);
        Assert.Equal("cranes", word.Word);
        word = Assert.Single(torchs);
        Assert.Equal("torchs", word.Word);

        // And the shuffle-like shape: every cell an anchor → both, in row-major
        // start order (the top row starts before the bottom row).
        var both = finder.FindWords(board, AllCells(board), 5);
        Assert.Equal(2, both.Count);
        Assert.Equal("cranes", both[0].Word);
        Assert.Equal("torchs", both[1].Word);
    }

    /// <summary>An anchor on the second segment (after the bend) must be picked up too.</summary>
    [Fact]
    public void StartBounding_AnchorAfterBend_IsFound()
    {
        // C-R-A right along row 0, bend down through N (1,2) — the anchor IS N.
        var board = FromRows(
            "CRAXX",
            "XXNXX",
            "XXEXX",
            "XXXXX",
            "XXXXX");
        var finder = Finder("crane");

        var found = finder.FindWords(board, Anchors((1, 2)), 5);

        var word = Assert.Single(found);
        Assert.Equal("crane", word.Word);
        Assert.Equal(new[] { (0, 0), (0, 1), (0, 2), (1, 2), (2, 2) }, word.Path);
    }

    /// <summary>
    /// The bound must compose with the Step 23/24 toggles: a straight-only,
    /// orthogonal-only word anchored at its far end is still found — and a word that
    /// needs a diagonal is still invisible with diagonals off, from any start.
    /// </summary>
    [Fact]
    public void StartBounding_TogglesStillApplied()
    {
        // CRANES straight along row 0; the anchor is the last cell (0,5), exactly
        // maxDepth-1 = 5 cells from the start (0,0) — the boundary case.
        var board = FromRows(
            "CRANES",
            "XXXXXX",
            "XXXXXX",
            "XXXXXX",
            "XXXXXX",
            "XXXXXX");
        var finder = Finder("cranes");

        var straight = Assert.Single(finder.FindWords(
            board, Anchors((0, 5)), 6, allowBentPaths: false, allowDiagonals: false));
        Assert.Equal("cranes", straight.Word);

        // A diagonal word with diagonals off stays invisible even though its anchor
        // sits right on the path (bounding may not loosen the direction rules).
        var diagonal = FromRows(
            "CXXXX",
            "XRXXX",
            "XXAXX",
            "XXXNX",
            "XXXXE");
        Assert.Empty(finder.FindWords(diagonal, Anchors((0, 0), (4, 4)), 5, allowDiagonals: false));
    }

    private static (int Row, int Col)[] AllCells(Board board)
    {
        var cells = new List<(int Row, int Col)>(board.Size * board.Size);
        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
                cells.Add((row, col));
        }

        return cells.ToArray();
    }

    // ---- pruning & board edges ----------------------------------------------

    [Fact]
    public void BoardOfQs_WithNoQWords_ReturnsEmpty()
    {
        // Every start letter fails the very first trie walk, so the DFS never
        // recurses at all — the whole call is dead-prefix-pruned away.
        var board = FromRows(
            "QQQQQQQQ",
            "QQQQQQQQ",
            "QQQQQQQQ",
            "QQQQQQQQ",
            "QQQQQQQQ",
            "QQQQQQQQ",
            "QQQQQQQQ",
            "QQQQQQQQ");
        var finder = Finder("crane", "torch");

        var found = finder.FindWords(board, Anchors((0, 0), (3, 3), (7, 7)), 3);

        Assert.Empty(found);
    }

    [Fact]
    public void NullCell_BlocksPathsThroughIt()
    {
        var board = FromRows(
            "XXXXX",
            "CRANE",
            "XXXXX",
            "XXXXX",
            "XXXXX");
        board[1, 3] = null; // hole between N and E
        var finder = Finder("crane");

        Assert.Empty(finder.FindWords(board, Anchors((1, 0)), 5));
    }

    [Fact]
    public void SameWordViaDifferentPaths_BothReported()
    {
        // CRANE once horizontally along row 0 and once vertically down column 0.
        var board = FromRows(
            "CRANE",
            "RXXXX",
            "AXXXX",
            "NXXXX",
            "EXXXX");
        var finder = Finder("crane");

        var found = finder.FindWords(board, Anchors((0, 4), (4, 0)), 5);

        Assert.Equal(2, found.Count);
        Assert.All(found, w => Assert.Equal("crane", w.Word));
        Assert.Contains(found, w => w.Path.SequenceEqual(new[] { (0, 0), (0, 1), (0, 2), (0, 3), (0, 4) }));
        Assert.Contains(found, w => w.Path.SequenceEqual(new[] { (0, 0), (1, 0), (2, 0), (3, 0), (4, 0) }));
    }

    // ---- perf smoke test -----------------------------------------------------

    /// <summary>
    /// The engine's hot path after a swap: all 112 orthogonally adjacent pairs on a
    /// random 8×8 board as anchor sets, trie from the default data/words-game.txt
    /// (Step 19: the game-grade dictionary, ~3.3× the legacy 10k trie). Must stay far
    /// below the 500 ms budget (typical run is a few tens of milliseconds).
    /// </summary>
    [Fact]
    public void Perf_AllAdjacentSwapAnchorsOnRandom8x8_CompletesUnderBudget()
    {
        var trie = new DictionaryService(FindRepoFile("data", "words-game.txt")).Trie;
        Assert.True(trie.Count > 25_000, "sanity: the game word list loaded");

        var cfg = GameConfig.Default with { BoardSize = 8, MinWordLength = 5, Seed = 20260817 };
        var board = new BoardGenerator().Generate(cfg, new StandardRandom(cfg.Seed!.Value));
        var finder = new WordFinder(trie);

        var pairs = new List<((int Row, int Col) A, (int Row, int Col) B)>();
        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
            {
                if (col + 1 < board.Size)
                    pairs.Add(((row, col), (row, col + 1)));
                if (row + 1 < board.Size)
                    pairs.Add(((row, col), (row + 1, col)));
            }
        }

        Assert.Equal(112, pairs.Count);

        var totalWords = 0;
        var stopwatch = Stopwatch.StartNew();
        foreach (var (a, b) in pairs)
            totalWords += finder.FindWords(board, Anchors(a, b), cfg.MinWordLength).Count;
        stopwatch.Stop();

        Assert.True(stopwatch.ElapsedMilliseconds < 500,
            $"112 anchored searches took {stopwatch.ElapsedMilliseconds} ms (budget 500 ms); total words found: {totalWords}.");
    }

    /// <summary>
    /// Locates a repo file by walking up from the test assembly directory (bin/Debug/net8.0)
    /// to the repo root, falling back to the current working directory. Works whether
    /// tests run from the repo root or the project directory.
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
