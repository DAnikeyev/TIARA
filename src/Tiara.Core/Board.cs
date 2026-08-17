namespace Tiara.Core;

/// <summary>
/// The N×N grid of letter tiles; a null cell is an empty slot (used during cascades).
/// Mutations are <see cref="Swap"/> (with its alias <see cref="RevertSwap"/>) and the
/// indexer setter (how the engine applies gravity/spawn in later steps).
/// </summary>
/// <remarks>
/// Board deliberately keeps default reference equality — it is a mutable container.
/// For "do these two boards hold the same content?" use <see cref="EqualsContent"/>.
/// </remarks>
public sealed class Board
{
    private readonly Tile?[,] _cells;

    /// <summary>Board dimension N (the grid is N×N).</summary>
    public int Size { get; }

    /// <summary>
    /// Counter for the next fresh tile id; part of the board state (copied by
    /// <see cref="Clone"/>, compared by <see cref="EqualsContent"/>) so tiles spawned
    /// in later steps never reuse the id of a tile that existed before.
    /// </summary>
    public int NextTileId { get; set; }

    /// <summary>Creates an empty (all-null) board of size × size cells. Row 0 is the top row.</summary>
    public Board(int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        _cells = new Tile?[size, size];
        Size = size;
    }

    /// <summary>The tile at (row, col), or null when the cell is empty.</summary>
    public Tile? this[int row, int col]
    {
        get
        {
            ThrowIfOutOfBounds(row, col);
            return _cells[row, col];
        }

        set
        {
            ThrowIfOutOfBounds(row, col);
            _cells[row, col] = value;
        }
    }

    /// <summary>All non-empty cells in row-major order (row 0 → N-1, col 0 → N-1 within a row).</summary>
    public IEnumerable<(int Row, int Col, Tile Tile)> Cells
    {
        get
        {
            for (var row = 0; row < Size; row++)
            {
                for (var col = 0; col < Size; col++)
                {
                    if (_cells[row, col] is { } tile)
                        yield return (row, col, tile);
                }
            }
        }
    }

    /// <summary>
    /// Unchecked cell read for hot loops that have already validated the coordinates
    /// — the word finder checks bounds once per step itself (Step 21). Same assembly
    /// only; out-of-range coordinates here are a caller bug, not a guard.
    /// </summary>
    internal Tile? CellUnchecked(int row, int col) => _cells[row, col];

    /// <summary>
    /// True when the two cells may be swapped: both in bounds, both non-null, and
    /// Manhattan distance exactly 1 (orthogonally adjacent).
    /// </summary>
    public bool CanSwap((int Row, int Col) a, (int Row, int Col) b) =>
        IsInBounds(a.Row, a.Col)
        && IsInBounds(b.Row, b.Col)
        && _cells[a.Row, a.Col] is not null
        && _cells[b.Row, b.Col] is not null
        && Math.Abs(a.Row - b.Row) + Math.Abs(a.Col - b.Col) == 1;

    /// <summary>
    /// Swaps the tiles at a and b; requires <see cref="CanSwap"/> to be true
    /// (throws <see cref="InvalidOperationException"/> otherwise).
    /// </summary>
    public void Swap((int Row, int Col) a, (int Row, int Col) b)
    {
        if (!CanSwap(a, b))
            throw new InvalidOperationException($"Cannot swap ({a.Row},{a.Col}) with ({b.Row},{b.Col}).");

        (_cells[a.Row, a.Col], _cells[b.Row, b.Col]) = (_cells[b.Row, b.Col], _cells[a.Row, a.Col]);
    }

    /// <summary>A swap is its own inverse, so reverting is simply swapping the same two cells again.</summary>
    public void RevertSwap((int Row, int Col) a, (int Row, int Col) b) => Swap(a, b);

    /// <summary>
    /// Deep copy: a new board with the same cell layout and <see cref="NextTileId"/>.
    /// Tile records are immutable, so the copy can safely share tile instances.
    /// </summary>
    public Board Clone()
    {
        var clone = new Board(Size) { NextTileId = NextTileId };
        Array.Copy(_cells, clone._cells, _cells.Length);
        return clone;
    }

    /// <summary>
    /// Content equality (for tests and engine bookkeeping): same <see cref="Size"/>,
    /// same <see cref="NextTileId"/>, and in every cell either both empty or two tiles
    /// with equal id and letter, compared row-major. Reference equality is unchanged.
    /// </summary>
    public bool EqualsContent(Board other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(this, other))
            return true;

        if (Size != other.Size || NextTileId != other.NextTileId)
            return false;

        for (var row = 0; row < Size; row++)
        {
            for (var col = 0; col < Size; col++)
            {
                // Tile is a record: != is value equality and handles nulls on either side.
                if (_cells[row, col] != other._cells[row, col])
                    return false;
            }
        }

        return true;
    }

    private bool IsInBounds(int row, int col) =>
        row >= 0 && row < Size && col >= 0 && col < Size;

    private void ThrowIfOutOfBounds(int row, int col)
    {
        if (!IsInBounds(row, col))
            throw new ArgumentOutOfRangeException($"({row},{col}) is outside the {Size}×{Size} board.");
    }
}
