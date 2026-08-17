using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// The board surface: renders one <see cref="TileView"/> per tile of a
/// <see cref="Core.Board"/> — kept in a dictionary keyed by tile id — and translates
/// mouse input into <see cref="SwapRequested"/>. Selection rules: same tile
/// deselects; an orthogonally adjacent tile swaps; any other tile moves the
/// selection. Dragging (press, move onto a neighbor, release) swaps in one gesture.
/// </summary>
/// <remarks>
/// Since Step 07 the board is only fully re-rendered on Restart/Shuffle/settings
/// changes (<see cref="RenderBoard"/>); during a move the <see cref="Player"/>
/// (<see cref="AnimationPlayer"/>) is the source of truth — it moves, fades, adds
/// and removes tile views per the engine's event log. While it plays,
/// <see cref="IsInputLocked"/> is held; a click while locked is routed to
/// <see cref="AnimationPlayer.RequestSkip"/> instead of being silently dropped, so
/// impatient players can fast-forward a move.
/// </remarks>
/// <remarks>
/// Step 11 adds the <see cref="PopupLabel"/> overlays: the player spawns one word
/// popup per cleared word at the word's centroid and a combo banner per combo wave,
/// both fire-and-forget — they never lock input (hit-testing off), retire themselves
/// when their float-and-fade finishes, and are swept by <see cref="ClearPopups"/>
/// on skip/cancel, at the end of every playback, and on <see cref="RenderBoard"/>,
/// so no popup ever survives into the next move.
/// </remarks>
public sealed class BoardControl : Canvas
{
    /// <summary>Checkerboard shade on even (row + col) cells.</summary>
    private static readonly Brush BackdropEven = Frozen(new SolidColorBrush(Color.FromRgb(0x26, 0x2C, 0x37)));

    /// <summary>Checkerboard shade on odd (row + col) cells — one subtle step lighter.</summary>
    private static readonly Brush BackdropOdd = Frozen(new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x40)));

    /// <summary>Lifetime of a word popup (rise + fade), in ms.</summary>
    private const int WordPopupMs = 700;

    /// <summary>How far a word popup floats up, in px.</summary>
    private const double WordPopupRisePx = 40;

    /// <summary>Lifetime of the combo banner (fade in place), in ms.</summary>
    private const int ComboBannerMs = 500;

    private readonly Dictionary<int, TileView> _tilesById = new();

    /// <summary>The live popup overlays (word popups, combo banner); empty while idle.</summary>
    private readonly List<PopupLabel> _popups = new();
    private Board? _board;
    private TilePos? _selected;
    private TilePos? _dragAnchor;

    /// <summary>The player asked for a swap of two orthogonally adjacent cells.</summary>
    public event EventHandler<SwapRequestedEventArgs>? SwapRequested;

    /// <summary>The player that animates engine event logs on this board.</summary>
    public AnimationPlayer Player { get; }

    /// <summary>While true board input is reduced to skip-clicks — the window holds this around animated playback.</summary>
    public bool IsInputLocked { get; set; }

    public BoardControl()
    {
        var background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1F, 0x27));
        background.Freeze();
        Background = background; // also makes the whole surface hit-testable, gaps included
        ClipToBounds = true;
        Player = new AnimationPlayer(this);
    }

    /// <summary>
    /// Full re-render: the checkerboard backdrop (one full-cell rectangle per cell,
    /// added first so every tile renders on top), then one <see cref="TileView"/> per
    /// non-empty cell at its cell position (translate transform — canvas offsets stay
    /// 0), a fresh (empty) selection, and the canvas sized to the board. Only called
    /// when the board is replaced wholesale (start, restart, shuffle, settings change)
    /// — never after a move, which the animation player plays through instead. Any
    /// live popups are swept first (<see cref="ClearPopups"/>).
    /// </summary>
    public void RenderBoard(Board board)
    {
        ArgumentNullException.ThrowIfNull(board);

        ClearPopups();
        _board = board;
        _selected = null;
        _dragAnchor = null;

        Children.Clear();
        _tilesById.Clear();

        Width = Height = board.Size * TileView.CellSize;

        RenderBackdrop(board);

        foreach (var (row, col, tile) in board.Cells)
        {
            var view = new TileView(tile.Id, tile.Letter);
            SetLeft(view, 0);
            SetTop(view, 0);
            view.SetCell(row, col);
            _tilesById[tile.Id] = view;
            Children.Add(view);
        }
    }

    /// <summary>
    /// The board backdrop: a checkerboard of static full-cell rectangles behind the
    /// tiles, alternating two subtle shades so the grid reads through the tile gaps.
    /// Pure <see cref="TileView.CellSize"/> math with plain canvas offsets (the cells
    /// never move); frozen brushes keep even a 20×20 board (400 cells) allocation-free
    /// per render beyond the rectangles themselves.
    /// </summary>
    private void RenderBackdrop(Board board)
    {
        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
            {
                var cell = new Rectangle
                {
                    Width = TileView.CellSize,
                    Height = TileView.CellSize,
                    Fill = (row + col) % 2 == 0 ? BackdropEven : BackdropOdd,
                };
                SetLeft(cell, col * TileView.CellSize);
                SetTop(cell, row * TileView.CellSize);
                Children.Add(cell);
            }
        }
    }

    /// <summary>Clears the selection highlight (after moves, restarts, shuffles).</summary>
    public void ClearSelection() => SetSelection(null);

    /// <summary>
    /// Adopts letter changes the engine made in place — only a shuffle does this
    /// (ids and positions survive, letters are re-dealt). The shuffle's event log
    /// carries no letter information, so the window calls this between
    /// <see cref="GameEngine.Shuffle"/> and playing the log: live views show their
    /// possibly-new letters, then the auto-clear cascade animates on top. Since
    /// Step 10 each change plays a quick letter flourish — fire and forget, and
    /// FastForward-safe like every tile animation.
    /// </summary>
    public void SyncTileLetters(Board board)
    {
        ArgumentNullException.ThrowIfNull(board);

        var lettersById = board.Cells.ToDictionary(cell => cell.Tile.Id, cell => cell.Tile.Letter);
        foreach (var view in _tilesById.Values)
        {
            if (lettersById.TryGetValue(view.TileId, out var letter) && letter != view.Letter)
                _ = view.SetLetterWithFlourish(letter); // fire and forget; the cascade plays on top of it
        }
    }

    /// <summary>The view of a tile id, or null when no such tile is on the board (already removed / not spawned).</summary>
    public TileView? TileById(int tileId) => _tilesById.TryGetValue(tileId, out var view) ? view : null;

    /// <summary>Snapshot of all live tile views (assertions, fast-forwarding a whole board).</summary>
    public IReadOnlyList<TileView> Tiles => _tilesById.Values.ToList();

    /// <summary>The view currently occupying a cell — swaps find their two tiles by their pre-move cells.</summary>
    internal TileView? TileAt(int row, int col)
    {
        foreach (var view in _tilesById.Values)
        {
            if (view.Row == row && view.Col == col)
                return view;
        }

        return null;
    }

    /// <summary>Creates a spawned tile's view already placed at (row, col) and tracked by id.</summary>
    internal TileView CreateTile(int tileId, char letter, int row, int col)
    {
        var view = new TileView(tileId, letter);
        SetLeft(view, 0);
        SetTop(view, 0);
        view.SetCell(row, col);
        _tilesById[tileId] = view;
        Children.Add(view);
        return view;
    }

    /// <summary>Takes a removed tile's view off the canvas and out of the id dictionary; no-op for unknown ids.</summary>
    internal void RemoveTile(int tileId)
    {
        if (_tilesById.Remove(tileId, out var view))
            Children.Remove(view);
    }

    /// <summary>Snapshot of the live popup overlays (assertions, tests).</summary>
    public IReadOnlyList<PopupLabel> Popups => _popups.ToList();

    /// <summary>
    /// Spawns a word popup (<c>WORD +points</c>) centered on <paramref name="centroid"/>
    /// — the pixel center of the word's removed cells. It floats up
    /// <see cref="WordPopupRisePx"/> while fading over <see cref="WordPopupMs"/>, then
    /// retires itself. Fire-and-forget: never awaited, never blocks input.
    /// </summary>
    internal PopupLabel ShowWordPopup(string word, int wave, Point centroid) =>
        ShowPopup(PopupLabel.WordScore(word, wave), centroid, WordPopupMs, WordPopupRisePx);

    /// <summary>
    /// Spawns the combo banner (<c>COMBO ×N</c>, N = wave+1) dead center on the board,
    /// fading in place over <see cref="ComboBannerMs"/> — no rise, it is a flash, not a float.
    /// </summary>
    internal PopupLabel ShowComboBanner(int wave) =>
        ShowPopup(PopupLabel.Combo(wave), new Point(Width / 2, Height / 2), ComboBannerMs, risePx: 0);

    /// <summary>
    /// The shared spawn path: measure, center on <paramref name="center"/>, add on top
    /// of everything else, track — then play the popup's life and take it off again
    /// when the animation (or a sweep) is done.
    /// </summary>
    private PopupLabel ShowPopup(PopupLabel popup, Point center, int durationMs, double risePx)
    {
        popup.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        SetLeft(popup, center.X - popup.DesiredSize.Width / 2);
        SetTop(popup, center.Y - popup.DesiredSize.Height / 2);
        Children.Add(popup);
        _popups.Add(popup);
        _ = RetireWhenDoneAsync(popup, durationMs, risePx);
        return popup;
    }

    /// <summary>
    /// The popup's self-retirement: wait out the float-and-fade (animations tick on
    /// the dispatcher, so this resumes on the UI thread), then untrack. If a sweep
    /// removed the popup meanwhile, <see cref="RemovePopup"/> is simply a no-op.
    /// </summary>
    private async Task RetireWhenDoneAsync(PopupLabel popup, int durationMs, double risePx)
    {
        await popup.PlayAsync(durationMs, risePx);
        RemovePopup(popup);
    }

    /// <summary>
    /// Takes one popup off the canvas and out of the tracking list, stopping any
    /// still-running clocks; no-op for unknown (already removed) popups.
    /// </summary>
    internal void RemovePopup(PopupLabel popup)
    {
        if (!_popups.Remove(popup))
            return;

        popup.FastForward(); // a popup removed mid-flight must not keep a live clock
        Children.Remove(popup);
    }

    /// <summary>
    /// Removes every popup instantly — the skip-click/cancel path, the end of every
    /// playback (a popup never survives its move), and the wholesale re-render.
    /// </summary>
    internal void ClearPopups()
    {
        while (_popups.Count > 0)
            RemovePopup(_popups[0]);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsInputLocked)
        {
            // A click anywhere mid-animation fast-forwards the move instead of selecting.
            Player.RequestSkip();
            return;
        }

        if (CellFromPoint(e.GetPosition(this)) is not { } cell)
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

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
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
