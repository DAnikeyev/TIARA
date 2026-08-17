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
        // is shorter than the minimum. (Out-of-bounds anchors are harmless: path
        // cells are always in bounds, so such an anchor simply never matches.)
        if (_trie.Count == 0 || _trie.MaxDepth < minLength || anchors.Count == 0)
            return results;

        var anchorSet = new HashSet<(int Row, int Col)>(anchors);
        var directions = allowDiagonals ? AllDirections : OrthogonalDirections;
        new Search(_trie, board, anchorSet, minLength, allowBentPaths, directions, results).Run();
        return results;
    }

    /// <summary>Per-invocation DFS state, so <see cref="WordFinder"/> itself stays reentrant.</summary>
    private sealed class Search
    {
        private readonly Trie _trie;
        private readonly Board _board;
        private readonly HashSet<(int Row, int Col)> _anchors;
        private readonly int _minLength;
        private readonly int _maxLength;
        private readonly bool _allowBent;
        private readonly int[] _directions;
        private readonly List<FoundWord> _results;
        private readonly List<(int Row, int Col)> _path = new();
        private int _anchorHits;

        public Search(
            Trie trie, Board board, HashSet<(int Row, int Col)> anchors, int minLength,
            bool allowBent, int[] directions, List<FoundWord> results)
        {
            _trie = trie;
            _board = board;
            _anchors = anchors;
            _minLength = minLength;
            _maxLength = trie.MaxDepth;
            _allowBent = allowBent;
            _directions = directions;
            _results = results;
        }

        public void Run()
        {
            foreach (var (row, col, tile) in _board.Cells)
            {
                if (!_trie.TryWalk(_trie.Root, tile.Letter, out var start))
                    continue; // no word in the dictionary starts with this letter

                _path.Add((row, col));
                _anchorHits = _anchors.Contains((row, col)) ? 1 : 0;

                foreach (var d in _directions)
                    Extend(row + DR[d], col + DC[d], start!, d, bent: false);

                _path.RemoveAt(_path.Count - 1);
            }
        }

        /// <summary>
        /// Extends the path to (row, col), the next cell in direction
        /// <paramref name="dir"/>. <paramref name="bent"/> is true once the path
        /// has used up its single bend; straight continuation stays in the same
        /// direction, a bend may switch to any direction except straight on or back.
        /// </summary>
        private void Extend(int row, int col, TrieNode node, int dir, bool bent)
        {
            if (row < 0 || row >= _board.Size || col < 0 || col >= _board.Size)
                return;

            if (_board[row, col] is not { } tile)
                return;

            if (!_trie.TryWalk(node, tile.Letter, out var walked) || walked is null)
                return; // dead prefix — prune the entire branch below it

            var next = walked;
            _path.Add((row, col));
            var anchorHere = _anchors.Contains((row, col));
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
