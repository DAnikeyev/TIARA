using Tiara.Core;

namespace Tiara.Tests;

public class BoardTests
{
    /// <summary>A 3×3 board where cell (row, col) holds tile id row*3+col, letter 'A'+id.</summary>
    private static Board FilledBoard()
    {
        var board = new Board(3);
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
                board[row, col] = new Tile(row * 3 + col, (char)('A' + row * 3 + col));
        }

        return board;
    }

    [Theory]
    [InlineData(1, 1, 1, 2)] // right neighbor
    [InlineData(1, 2, 1, 1)] // left neighbor
    [InlineData(1, 1, 2, 1)] // below
    [InlineData(2, 1, 1, 1)] // above
    [InlineData(0, 0, 0, 1)] // top-left edge
    [InlineData(2, 2, 1, 2)] // bottom-right edge
    public void CanSwap_AcceptsOrthogonalNeighbors(int ar, int ac, int br, int bc)
    {
        var board = FilledBoard();

        Assert.True(board.CanSwap((ar, ac), (br, bc)));
    }

    [Theory]
    [InlineData(-1, 0, 0, 0)]
    [InlineData(0, -1, 0, 0)]
    [InlineData(3, 0, 2, 0)]
    [InlineData(0, 3, 0, 2)]
    [InlineData(0, 0, -1, 0)]
    [InlineData(0, 0, 3, 0)]
    public void CanSwap_RejectsOutOfBounds(int ar, int ac, int br, int bc)
    {
        var board = FilledBoard();

        Assert.False(board.CanSwap((ar, ac), (br, bc)));
    }

    [Theory]
    [InlineData(0, 0, 1, 1)] // diagonal
    [InlineData(2, 2, 1, 1)]
    [InlineData(0, 0, 0, 2)] // distance 2, same row
    [InlineData(0, 0, 2, 0)] // distance 2, same column
    [InlineData(1, 1, 1, 1)] // same cell
    public void CanSwap_RejectsNonAdjacentCells(int ar, int ac, int br, int bc)
    {
        var board = FilledBoard();

        Assert.False(board.CanSwap((ar, ac), (br, bc)));
    }

    [Fact]
    public void CanSwap_RejectsNullCells()
    {
        var board = FilledBoard();
        board[1, 2] = null; // punch a hole next to (1,1)

        Assert.False(board.CanSwap((1, 1), (1, 2)));
        Assert.True(board.CanSwap((1, 1), (1, 0)), "only the cell next to the hole is affected");

        var empty = new Board(3);
        Assert.False(empty.CanSwap((0, 0), (0, 1)));
    }

    [Fact]
    public void Swap_ExchangesBothTilesAndLeavesOthersUntouched()
    {
        var board = FilledBoard();

        board.Swap((0, 0), (0, 1));

        Assert.Equal(new Tile(1, 'B'), board[0, 0]);
        Assert.Equal(new Tile(0, 'A'), board[0, 1]);
        Assert.Equal(new Tile(2, 'C'), board[0, 2]);
        Assert.Equal(new Tile(3, 'D'), board[1, 0]);
    }

    [Fact]
    public void Swap_InvalidMove_ThrowsInvalidOperationException()
    {
        var board = FilledBoard();

        Assert.Throws<InvalidOperationException>(() => board.Swap((0, 0), (1, 1)));
        Assert.Throws<InvalidOperationException>(() => board.Swap((0, 0), (0, 2)));
        Assert.Throws<InvalidOperationException>(() => board.Swap((0, 0), (-1, 0)));
    }

    [Fact]
    public void SwapTwiceViaRevertSwap_ContentEqualsOriginal()
    {
        var board = FilledBoard();
        var snapshot = board.Clone();

        board.Swap((1, 0), (1, 1));
        Assert.False(board.EqualsContent(snapshot), "the swap actually changed the board");

        board.RevertSwap((1, 0), (1, 1)); // a swap is its own inverse
        Assert.True(board.EqualsContent(snapshot));
    }

    [Fact]
    public void Clone_IsAnIndependentCopy()
    {
        var board = FilledBoard();
        var clone = board.Clone();

        Assert.NotSame(board, clone);
        Assert.True(clone.EqualsContent(board));

        clone.Swap((0, 0), (0, 1)); // mutating the clone must not touch the original
        Assert.Equal(new Tile(0, 'A'), board[0, 0]);
        Assert.False(clone.EqualsContent(board));
    }

    [Fact]
    public void Clone_CopiesNextTileId()
    {
        var board = FilledBoard();
        board.NextTileId = 42;

        Assert.Equal(42, board.Clone().NextTileId);
    }

    [Fact]
    public void Cells_YieldsOnlyNonEmptyCellsInRowMajorOrder()
    {
        var board = FilledBoard();
        board[0, 2] = null;
        board[2, 0] = null;

        var cells = board.Cells.ToList();

        Assert.Equal(7, cells.Count);
        Assert.Equal(new[] { (0, 0), (0, 1), (1, 0), (1, 1), (1, 2), (2, 1), (2, 2) },
            cells.Select(c => (c.Row, c.Col)));
        Assert.All(cells, c => Assert.NotNull(c.Tile));
    }

    [Fact]
    public void EqualsContent_DiffersWhenCellsOrNextTileIdDiffer()
    {
        var board = FilledBoard();
        var same = FilledBoard();
        Assert.True(board.EqualsContent(same), "same layout built independently");

        var movedLetter = FilledBoard();
        movedLetter.Swap((0, 0), (0, 1));
        Assert.False(board.EqualsContent(movedLetter));

        var otherCounter = FilledBoard();
        otherCounter.NextTileId = 99;
        Assert.False(board.EqualsContent(otherCounter), "NextTileId is part of the content");
    }

    [Fact]
    public void IndexerAndCtor_ValidateBoundsAndSize()
    {
        var board = new Board(3);

        Assert.Throws<ArgumentOutOfRangeException>(() => board[3, 0] = new Tile(0, 'A'));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = board[0, 3]);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Board(0));
    }
}
