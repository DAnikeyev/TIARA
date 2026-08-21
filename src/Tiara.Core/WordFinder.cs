namespace Tiara.Core;

/// <summary>
/// A dictionary word located on the board: the word (lower-case, as stored in the
/// trie) plus the cells it was traced over, in reading order (path start → end).
/// </summary>
public sealed record FoundWord(string Word, List<(int Row, int Col)> Path);

/// <summary>
/// Finds every dictionary word traceable along a contiguous in-bounds path of one
/// or two straight segments: a run in one direction, optionally turning exactly
/// once (any direction except continuing straight or reversing) and continuing.
/// The search is pruned by the prefix trie at every step (dead prefix → branch
/// cut) and never extends a path past <see cref="Trie.MaxDepth"/>. Straight-only
/// mode (<c>allowBentPaths: false</c>, Step 23) prunes the bend branch entirely,
/// leaving the 8 straight directions.
/// </summary>
/// <remarks>
/// Anchor handling: a word is kept only when its path covers at least one anchor
/// cell (the two swapped cells after a move — a new word cannot exist elsewhere).
/// The simplest correct formulation enumerates every start cell and direction but
/// records only anchor-covering words; with trie pruning and the depth bound this
/// is trivial cost for N=8. Because a path uniquely determines its start cell and
/// step directions, the DFS generates each path exactly once — the same word found
/// via different paths yields separate results, and a duplicate word+path cannot occur.
/// Since Step 21 a start cell that provably cannot reach any anchor within the
/// trie's longest word is skipped before any trie walking (see <c>Search.Run</c>) —
/// an exact bound that never drops a findable word but cuts the far-corner starts
/// entirely on big boards.
/// </remarks>
public sealed class WordFinder
{
    /// <summary>
    /// Row offsets of the 8 directions (orthogonal + diagonal), ordered so that
    /// direction 7-i is the opposite (reversal) of direction i.
    /// </summary>
    private static readonly int[] DR = { -1, -1, -1, 0, 0, 1, 1, 1 };

    /// <summary>Column offsets of the 8 directions; see <see cref="DR"/> for the ordering invariant.</summary>
    private static readonly int[] DC = { -1, 0, 1, -1, 1, -1, 0, 1 };

    /// <summary>All 8 step directions (orthogonal + diagonal indices into <see cref="DR"/>/<see cref="DC"/>).</summary>
    private static readonly int[] AllDirections = { 0, 1, 2, 3, 4, 5, 6, 7 };

    /// <summary>
    /// The orthogonal subset (up/left/right/down — the indices with a zero row or
    /// column offset). Used when diagonals are disabled: both straight runs and bent
    /// segments may only step in these directions.
    /// </summary>
    private static readonly int[] OrthogonalDirections = { 1, 3, 4, 6 };

    private readonly Trie _trie;

    /// <summary>The trie this finder searches — also the engine's entry into the shared smart-drop planner.</summary>
    public Trie Trie => _trie;

    public WordFinder(Trie trie)
    {
        ArgumentNullException.ThrowIfNull(trie);
        _trie = trie;
    }

    /// <summary>
    /// Returns all words of length ≥ <paramref name="minLength"/> that can be traced
    /// along a 1- or 2-segment line whose path covers at least one anchor cell.
    /// A word is recorded the moment its terminal node is reached — it may end
    /// mid-extension while the DFS continues toward longer words on the same line.
    /// <paramref name="allowBentPaths"/> false (Step 23) prunes the bend branch
    /// entirely: only straight lines are considered. <paramref name="allowDiagonals"/>
    /// false (Step 24) restricts every step — straight or bent — to the orthogonal
    /// directions (horizontal/vertical segments only).
    /// </summary>
    public IReadOnlyList<FoundWord> FindWords(
        Board board,
        IReadOnlyList<(int Row, int Col)> anchors,
        int minLength,
        bool allowBentPaths = true,
        bool allowDiagonals = true)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(anchors);
        ArgumentOutOfRangeException.ThrowIfLessThan(minLength, 1);

        var results = new List<FoundWord>();

        // Nothing findable with an empty dictionary, or when even the longest word
        // is shorter than the minimum.
        if (_trie.Count == 0 || _trie.MaxDepth < minLength || anchors.Count == 0)
            return results;

        // The anchor predicate as a row-major boolean mask (Step 21) — one index read
        // per visited cell instead of a hash lookup. Out-of-bounds anchors can never
        // be covered (path cells are always in bounds), so they are dropped up front;
        // with none left, no word can qualify.
        var size = board.Size;
        var mask = new bool[size * size];
        var anchorCells = new List<(int Row, int Col)>(anchors.Count);
        foreach (var (row, col) in anchors)
        {
            if (row < 0 || row >= size || col < 0 || col >= size)
                continue;

            mask[row * size + col] = true;
            anchorCells.Add((row, col));
        }

        if (anchorCells.Count == 0)
            return results;

        var directions = allowDiagonals ? AllDirections : OrthogonalDirections;
        new Search(_trie, board, mask, anchorCells, minLength, allowBentPaths, directions, results).Run();
        return results;
    }

    /// <summary>Per-invocation DFS state, so <see cref="WordFinder"/> itself stays reentrant.</summary>
    private sealed class Search
    {
        private readonly Trie _trie;
        private readonly Board _board;
        private readonly bool[] _anchors;
        private readonly List<(int Row, int Col)> _anchorCells;
        private readonly int _minLength;
        private readonly int _maxLength;
        private readonly bool _allowBent;
        private readonly int[] _directions;
        private readonly List<FoundWord> _results;
        private readonly List<(int Row, int Col)> _path = new();
        private readonly int _size;
        private int _anchorHits;

        public Search(
            Trie trie, Board board, bool[] anchors, List<(int Row, int Col)> anchorCells, int minLength,
            bool allowBent, int[] directions, List<FoundWord> results)
        {
            _trie = trie;
            _board = board;
            _anchors = anchors;
            _anchorCells = anchorCells;
            _minLength = minLength;
            _maxLength = trie.MaxDepth;
            _allowBent = allowBent;
            _directions = directions;
            _size = board.Size;
            _results = results;
        }

        public void Run()
        {
            for (var row = 0; row < _size; row++)
            {
                for (var col = 0; col < _size; col++)
                {
                    if (_board.CellUnchecked(row, col) is not { } tile)
                        continue;

                    // Start bounding (Step 21): a recorded word's path covers an
                    // anchor, and each of a path's at most _maxLength steps moves at
                    // most one cell per axis — so any anchor a word from here could
                    // cover lies within _maxLength-1 king-moves of the start. A start
                    // with no anchor that close can contribute nothing and is skipped
                    // before any trie walking. At _maxLength ≥ board diameter this
                    // never fires; on big boards it cuts the far-corner starts entirely.
                    if (!StartCanReachAnchor(row, col))
                        continue;

                    if (!_trie.TryWalk(_trie.Root, tile.Letter, out var start))
                        continue; // no word in the dictionary starts with this letter

                    _path.Add((row, col));
                    _anchorHits = _anchors[row * _size + col] ? 1 : 0;

                    foreach (var d in _directions)
                        Extend(row + DR[d], col + DC[d], start!, d, bent: false);

                    _path.RemoveAt(_path.Count - 1);
                }
            }
        }

        /// <summary>
        /// True when some anchor sits within <see cref="_maxLength"/>-1 steps on both
        /// axes of (row, col) — the exact reach of any word path started there. An
        /// anchor on the start cell itself (the shuffle case, where every cell is an
        /// anchor) answers instantly off the mask.
        /// </summary>
        private bool StartCanReachAnchor(int row, int col)
        {
            if (_anchors[row * _size + col])
                return true;

            var reach = _maxLength - 1;
            foreach (var (anchorRow, anchorCol) in _anchorCells)
            {
                var dr = anchorRow - row;
                if (dr > reach || dr < -reach)
                    continue;

                var dc = anchorCol - col;
                if (dc <= reach && dc >= -reach)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Extends the path to (row, col), the next cell in direction
        /// <paramref name="dir"/>. <paramref name="bent"/> is true once the path
        /// has used up its single bend; straight continuation stays in the same
        /// direction, a bend may switch to any direction except straight on or back.
        /// </summary>
        private void Extend(int row, int col, TrieNode node, int dir, bool bent)
        {
            if (row < 0 || row >= _size || col < 0 || col >= _size)
                return;

            if (_board.CellUnchecked(row, col) is not { } tile)
                return;

            if (!_trie.TryWalk(node, tile.Letter, out var walked))
                return; // dead prefix — prune the entire branch below it

            var next = walked!; // TryWalk's true means the child exists
            _path.Add((row, col));
            var anchorHere = _anchors[row * _size + col];
            if (anchorHere)
                _anchorHits++;

            if (next.IsWord && _path.Count >= _minLength && _anchorHits > 0)
                _results.Add(new FoundWord(next.Word!, new List<(int Row, int Col)>(_path)));

            // Nothing longer than the longest dictionary word can match: stop extending.
            if (_path.Count < _maxLength)
            {
                // Segment continues straight…
                Extend(row + DR[dir], col + DC[dir], next, dir, bent);

                // …or bends exactly once (d2 is neither dir nor its opposite, 7-dir).
                // Straight-only mode (Step 23) never takes the bend branch; with
                // diagonals disabled (Step 24) the bend candidates are already the
                // orthogonal subset.
                if (_allowBent && !bent)
                {
                    foreach (var d in _directions)
                    {
                        if (d == dir || d == 7 - dir)
                            continue;

                        Extend(row + DR[d], col + DC[d], next, d, bent: true);
                    }
                }
            }

            if (anchorHere)
                _anchorHits--;
            _path.RemoveAt(_path.Count - 1);
        }
    }
}
