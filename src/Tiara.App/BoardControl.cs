using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// The board surface: renders one <see cref="TileView"/> per tile of a
/// <see cref="Core.Board"/> at (col*CellSize, row*CellSize) — kept in a dictionary
/// keyed by tile id — and translates mouse input into <see cref="SwapRequested"/>.
/// Selection rules: same tile deselects; an orthogonally adjacent tile swaps; any
/// other tile moves the selection. Dragging (press, move onto a neighbor, release)
/// swaps in one gesture.
/// </summary>
/// <remarks>
/// Step 06 is the instant, animation-free shell: <see cref="ApplyMoveEvents"/>
/// re-renders the engine's final board in one snap. Step 07's animation player will
/// take over that method and consume the event log wave by wave;
/// <see cref="IsInputLocked"/> (set by the window around every engine call) is the
/// hook that keeps input dead while a move is being processed.
/// </remarks>
public sealed class BoardControl : Canvas
{
    private readonly Dictionary<int, TileView> _tilesById = new();
    private Board? _board;
    private TilePos? _selected;
    private TilePos? _dragAnchor;

    /// <summary>The player asked for a swap of two orthogonally adjacent cells.</summary>
    public event EventHandler<SwapRequestedEventArgs>? SwapRequested;

    /// <summary>While true all mouse input is ignored — the window holds this around engine calls (groundwork for Step 07's timed playback).</summary>
    public bool IsInputLocked { get; set; }

    public BoardControl()
    {
        var background = new SolidColorBrush(Color.FromRgb(0x2E, 0x34, 0x40));
        background.Freeze();
        Background = background; // also makes the whole surface hit-testable, gaps included
        ClipToBounds = true;
    }

    /// <summary>
    /// Full re-render: one <see cref="TileView"/> per non-empty cell at its cell
    /// position, a fresh (empty) selection, and the canvas sized to the board.
    /// Idempotent — the instant playback path simply calls it again.
    /// </summary>
    public void RenderBoard(Board board)
    {
        ArgumentNullException.ThrowIfNull(board);

        _board = board;
        _selected = null;
        _dragAnchor = null;

        Children.Clear();
        _tilesById.Clear();

        Width = Height = board.Size * TileView.CellSize;

        foreach (var (row, col, tile) in board.Cells)
        {
            var view = new TileView(tile.Id, tile.Letter);
            var origin = TileView.PositionOf(row, col);
            SetLeft(view, origin.X);
            SetTop(view, origin.Y);
            _tilesById[tile.Id] = view;
            Children.Add(view);
        }
    }

    /// <summary>
    /// Instant playback (Step 06): the engine's board already reflects the entire
    /// event log when this is called, so a single full re-render "plays" the whole
    /// move. Step 07's animation player will replace the body — same entry point,
    /// walking <paramref name="events"/> in order instead of snapping.
    /// </summary>
    public void ApplyMoveEvents(IReadOnlyList<IEngineEvent> events, Board finalBoard)
    {
        _ = events; // unused in instant mode; the parameter is the Step 07 hand-off point
        RenderBoard(finalBoard);
    }

    /// <summary>Clears the selection highlight (after moves, restarts, shuffles).</summary>
    public void ClearSelection() => SetSelection(null);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsInputLocked || CellFromPoint(e.GetPosition(this)) is not { } cell)
            return;

        if (_selected is { } selected)
        {
            if (cell == selected)
            {
                SetSelection(null); // same tile → deselect
                return;
            }

            if (IsAdjacent(selected, cell))
            {
                RequestSwap(selected, cell); // adjacent tile → swap
                return;
            }

            // Non-adjacent tile → the selection moves here; drag may start from it.
        }

        SetSelection(cell);
        _dragAnchor = cell;
        CaptureMouse(); // keep receiving moves while the button is held
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragAnchor is not { } anchor || IsInputLocked || e.LeftButton != MouseButtonState.Pressed)
            return;

        if (CellFromPoint(e.GetPosition(this)) is { } cell && cell != anchor && IsAdjacent(anchor, cell))
            RequestSwap(anchor, cell); // dragged onto a neighbor → swap in one gesture
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndDrag();
    }

    private void RequestSwap(TilePos a, TilePos b)
    {
        EndDrag();
        SetSelection(null);
        SwapRequested?.Invoke(this, new SwapRequestedEventArgs(a, b));
    }

    private void EndDrag()
    {
        _dragAnchor = null;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
    }

    private void SetSelection(TilePos? cell)
    {
        if (_selected is { } previous && TryGetView(previous, out var oldView))
            oldView.ApplySelected(false);

        _selected = cell;

        if (cell is { } next && TryGetView(next, out var newView))
            newView.ApplySelected(true);
    }

    private bool TryGetView(TilePos pos, out TileView view)
    {
        view = null!;
        return _board?[pos.Row, pos.Col] is { } tile && _tilesById.TryGetValue(tile.Id, out view!);
    }

    /// <summary>The cell under a canvas point, or null when outside the board / over an empty cell.</summary>
    private TilePos? CellFromPoint(Point point)
    {
        if (_board is null || point.X < 0 || point.Y < 0)
            return null;

        var col = (int)(point.X / TileView.CellSize);
        var row = (int)(point.Y / TileView.CellSize);

        if (row >= _board.Size || col >= _board.Size || _board[row, col] is null)
            return null;

        return new TilePos(row, col);
    }

    private static bool IsAdjacent(TilePos a, TilePos b) =>
        Math.Abs(a.Row - b.Row) + Math.Abs(a.Col - b.Col) == 1;
}

/// <summary>Payload of <see cref="BoardControl.SwapRequested"/>: the two cells to swap.</summary>
public sealed class SwapRequestedEventArgs : EventArgs
{
    public SwapRequestedEventArgs(TilePos a, TilePos b)
    {
        A = a;
        B = b;
    }

    /// <summary>First swapped cell (the selection or the drag anchor).</summary>
    public TilePos A { get; }

    /// <summary>Second swapped cell (the click/drag target).</summary>
    public TilePos B { get; }
}
