using Tiara.Core;

namespace Tiara.Mobile.Game;

/// <summary>
/// The board surface (Step 20): one <see cref="TileVisual"/> per tile of a
/// <see cref="Board"/> in an <see cref="AbsoluteLayout"/>, plus a checkerboard
/// backdrop, swap-target outlines and floating popups — the MAUI twin of the WPF
/// BoardControl. Input: tap-to-select then tap-adjacent-to-swap, or a short swipe on
/// a tile towards its neighbor; a tap while input is locked fast-forwards the running
/// move instead of selecting.
/// </summary>
public sealed class BoardView : AbsoluteLayout
{
    private static readonly Color BoardBackground = Color.FromArgb("#1B1F27");
    private static readonly Color BackdropEven = Color.FromArgb("#262C37");
    private static readonly Color BackdropOdd = Color.FromArgb("#2A3140");
    private static readonly Color AffordanceStroke = Color.FromArgb("#A6E8B44D");
    private static readonly Color AffordanceFill = Color.FromArgb("#1AFFD966");
    private static readonly Color PopupInk = Color.FromArgb("#FFD966");
    private static readonly Color BannerInk = Colors.White;

    /// <summary>Lifetime of a word popup (rise + fade), in ms.</summary>
    private const int WordPopupMs = 700;

    /// <summary>How far a word popup floats up, in dip.</summary>
    private const double WordPopupRise = 40;

    /// <summary>Lifetime of the combo banner, in ms.</summary>
    private const int ComboBannerMs = 500;

    /// <summary>Lifetime of the "New best!" banner, in ms.</summary>
    private const int NewBestBannerMs = 1600;

    /// <summary>Lifetime of the dead-board round summary banner, in ms.</summary>
    private const int RoundOverBannerMs = 5000;

    /// <summary>Hint flash rhythm: pulse count × pulse duration, in ms.</summary>
    private const int HintPulses = 3;

    private const int HintPulseMs = 200;

    private readonly Dictionary<int, TileVisual> _tilesById = new();
    private readonly List<Label> _popups = new();
    private readonly List<Label> _banners = new();
    private readonly List<Border> _affordances = new();

    private Board? _board;
    private (int Row, int Col)? _selected;
    private (int Row, int Col)? _panAnchor;
    private bool _panConsumed;

    /// <summary>Generation of the running hint flash; bumping it retires the pulse loop early.</summary>
    private int _hintRun;

    public BoardView()
    {
        BackgroundColor = BoardBackground;
        IsClippedToBounds = true;
        Player = new MobileAnimationPlayer(this);
    }

    /// <summary>The player asked for a swap of two orthogonally adjacent cells.</summary>
    public event Action<(int Row, int Col), (int Row, int Col)>? SwapRequested;

    /// <summary>The player that animates engine event logs on this board.</summary>
    public MobileAnimationPlayer Player { get; }

    private bool _isInputLocked;

    /// <summary>
    /// While true board input is reduced to skip-taps — the game page holds this
    /// around animated playback and compositions. Setting it clears the swap-target
    /// outlines and retires a running hint flash.
    /// </summary>
    public bool IsInputLocked
    {
        get => _isInputLocked;
        set
        {
            _isInputLocked = value;
            if (value)
                _hintRun++;
            UpdateAffordances();
        }
    }

    /// <summary>The board this view last rendered (read-only diagnostic).</summary>
    public Board? Board => _board;

    /// <summary>The selected cell, or null — read-only diagnostic.</summary>
    public (int Row, int Col)? SelectedCell => _selected;

    /// <summary>Snapshot of all live tile visuals (diagnostics; skip fast-forwards them).</summary>
    public IReadOnlyList<TileVisual> Tiles => _tilesById.Values.ToList();

    /// <summary>The view of a tile id, or null when no such tile is on the board.</summary>
    public TileVisual? TileById(int tileId) => _tilesById.TryGetValue(tileId, out var view) ? view : null;

    /// <summary>The view currently occupying a cell — swaps find their two tiles by their pre-move cells.</summary>
    public TileVisual? TileAt(int row, int col) =>
        _tilesById.Values.FirstOrDefault(v => v.Row == row && v.Col == col);

    /// <summary>
    /// Full re-render: the checkerboard backdrop, then one <see cref="TileVisual"/> per
    /// non-empty cell, a fresh (empty) selection, and the view sized to the board. Only
    /// called when the board is replaced wholesale (start, restart, shuffle, settings).
    /// </summary>
    public void RenderBoard(Board board)
    {
        ArgumentNullException.ThrowIfNull(board);

        ClearPopups();
        ClearBanners(); // the round-over banner dies with the board it summarized
        _board = board;
        _selected = null;
        _panAnchor = null;
        _affordances.Clear(); // Children.Clear() below takes the outlines off the view
        _hintRun++; // views are about to be discarded — a running hint flash retires

        Children.Clear();
        _tilesById.Clear();

        WidthRequest = HeightRequest = board.Size * TileVisual.CellSize;

        RenderBackdrop(board);

        foreach (var (row, col, tile) in board.Cells)
        {
            var view = CreateTile(tile.Id, tile.Letter, row, col);
            view.SetCell(row, col);
        }
    }

    private void RenderBackdrop(Board board)
    {
        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
            {
                var cell = new Border
                {
                    InputTransparent = true,
                    BackgroundColor = (row + col) % 2 == 0 ? BackdropEven : BackdropOdd,
                    StrokeShape = Rounded(8),
                };
                SetLayoutBounds((IView)cell, new Rect(
                    col * TileVisual.CellSize, row * TileVisual.CellSize,
                    TileVisual.CellSize, TileVisual.CellSize));
                Children.Add(cell);
            }
        }
    }

    private static Microsoft.Maui.Controls.Shapes.RoundRectangle Rounded(double radius) => new()
    {
        CornerRadius = (float)radius,
    };

    /// <summary>Creates a tile visual at (row, col), wired for tap/swipe input, and tracked by id.</summary>
    public TileVisual CreateTile(int tileId, char letter, int row, int col)
    {
        var view = new TileVisual(tileId, letter);
        SetLayoutBounds((IView)view, new Rect(0, 0, TileVisual.CellSize, TileVisual.CellSize));
        view.SetCell(row, col);
        WireInput(view);
        _tilesById[tileId] = view;
        Children.Add(view);
        return view;
    }
    /// <summary>Attaches tap and pan handling to one tile visual.</summary>
    private void WireInput(TileVisual view)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => OnTileTapped(view);
        view.GestureRecognizers.Add(tap);

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, e) => OnTilePan(view, e);
        view.GestureRecognizers.Add(pan);
    }

    private void OnTileTapped(TileVisual view)
    {
        if (IsInputLocked)
        {
            // A tap anywhere mid-animation fast-forwards the move instead of selecting.
            Player.RequestSkip();
            return;
        }

        var cell = (view.Row, view.Col);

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

            // Non-adjacent tile → the selection moves here.
        }

        SetSelection(cell);
    }

    private void OnTilePan(TileVisual view, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _panAnchor = IsInputLocked ? null : (view.Row, view.Col);
                _panConsumed = false;
                return;

            case GestureStatus.Running:
            {
                if (_panAnchor is not { } anchor || _panConsumed || IsInputLocked)
                    return;

                // One cell's swipe in dip, scaled with the whole board (big boards shrink).
                var threshold = TileVisual.CellSize * 0.45 * Math.Max(0.25, Scale);
                var (dx, dy) = (e.TotalX, e.TotalY);
                if (Math.Abs(dx) < threshold && Math.Abs(dy) < threshold)
                    return;

                var (dRow, dCol) = Math.Abs(dx) > Math.Abs(dy)
                    ? (0, Math.Sign(dx))
                    : (Math.Sign(dy), 0);

                var target = (Row: anchor.Row + dRow, Col: anchor.Col + dCol);
                _panConsumed = true;
                if (_board is not null
                    && target.Row >= 0 && target.Row < _board.Size
                    && target.Col >= 0 && target.Col < _board.Size)
                {
                    RequestSwap(anchor, target); // swiped onto a neighbor → swap in one gesture
                }

                return;
            }

            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                _panAnchor = null;
                _panConsumed = false;
                return;
        }
    }

    private void RequestSwap((int Row, int Col) a, (int Row, int Col) b)
    {
        _panAnchor = null;
        SetSelection(null);
        SwapRequested?.Invoke(a, b);
    }

    /// <summary>Clears the selection highlight (after moves, restarts, shuffles).</summary>
    public void ClearSelection() => SetSelection(null);

    private void SetSelection((int Row, int Col)? cell)
    {
        if (_selected is { } previous && TileAt(previous.Row, previous.Col) is { } oldView)
            oldView.ApplySelected(false);

        _selected = cell;

        if (cell is { } next && TileAt(next.Row, next.Col) is { } newView)
            newView.ApplySelected(true);

        UpdateAffordances();
    }

    /// <summary>
    /// Swap-target affordance: while a tile is selected and input is not locked, every
    /// in-bounds orthogonal neighbor cell of the selection carries a soft golden outline
    /// on top of everything — showing where a swap can go. Pure decoration
    /// (<see cref="VisualElement.InputTransparent"/>), rebuilt on every selection change.
    /// </summary>
    private void UpdateAffordances()
    {
        foreach (var outline in _affordances)
            Children.Remove(outline);
        _affordances.Clear();

        if (_selected is not { } selected || _board is null || IsInputLocked)
            return;

        foreach (var (row, col) in NeighborsOf(selected))
        {
            var outline = new Border
            {
                InputTransparent = true,
                Stroke = AffordanceStroke,
                StrokeThickness = 1.5,
                BackgroundColor = AffordanceFill,
                StrokeShape = Rounded(10),
            };
            SetLayoutBounds((IView)outline, new Rect(
                col * TileVisual.CellSize, row * TileVisual.CellSize,
                TileVisual.CellSize, TileVisual.CellSize));
            _affordances.Add(outline);
            Children.Add(outline);
        }
    }

    private IEnumerable<(int Row, int Col)> NeighborsOf((int Row, int Col) cell)
    {
        if (_board is null)
            yield break;

        if (cell.Row > 0)
            yield return (cell.Row - 1, cell.Col);
        if (cell.Row + 1 < _board.Size)
            yield return (cell.Row + 1, cell.Col);
        if (cell.Col > 0)
            yield return (cell.Row, cell.Col - 1);
        if (cell.Col + 1 < _board.Size)
            yield return (cell.Row, cell.Col + 1);
    }

    /// <summary>
    /// The Hint flash: pulses the two tiles of an engine-verified valid swap —
    /// fire-and-forget, never locking input and never touching engine state. The run is
    /// generation-guarded: a newer hint, a re-render or the input lock retires a running
    /// flash before its next pulse.
    /// </summary>
    public async Task ShowHintPulse((int Row, int Col) a, (int Row, int Col) b)
    {
        var run = ++_hintRun; // also retires any flash still running
        var viewA = TileAt(a.Row, a.Col);
        var viewB = TileAt(b.Row, b.Col);
        if (viewA is null || viewB is null)
            return; // defensive: the page only calls this with engine-verified cells

        for (var pulse = 0; pulse < HintPulses; pulse++)
        {
            if (run != _hintRun || IsInputLocked)
                return;

            await Task.WhenAll(viewA.HintPulse(1, HintPulseMs), viewB.HintPulse(1, HintPulseMs));
        }
    }

    /// <summary>
    /// Adopts letter changes the engine made in place — only a shuffle does this. The
    /// shuffle's event log carries no letter information, so the page calls this between
    /// <see cref="GameEngine.Shuffle"/> and playing the log: live visuals show their
    /// possibly-new letters, then the auto-clear cascade animates on top.
    /// </summary>
    public void SyncTileLetters(Board board)
    {
        ArgumentNullException.ThrowIfNull(board);

        var lettersById = board.Cells.ToDictionary(cell => cell.Tile.Id, cell => cell.Tile.Letter);
        foreach (var view in _tilesById.Values)
        {
            if (lettersById.TryGetValue(view.TileId, out var letter) && letter != view.Letter)
                _ = view.SetLetterWithFlourish(letter); // fire and forget; the cascade plays on top
        }
    }

    /// <summary>Takes a removed tile's visual off the view; no-op for unknown ids.</summary>
    public void RemoveTile(int tileId)
    {
        if (_tilesById.Remove(tileId, out var view))
            Children.Remove(view);
    }

    /// <summary>Snapshot of the live popup overlays (diagnostics).</summary>
    public IReadOnlyList<Label> Popups => _popups.ToList();

    /// <summary>Snapshot of the live banners (diagnostics).</summary>
    public IReadOnlyList<Label> Banners => _banners.ToList();

    /// <summary>Spawns a word popup (<c>WORD +points</c>) at the word's centroid; retires itself.</summary>
    public void ShowWordPopup(string word, int wave, IEnumerable<TilePos> cells)
    {
        var centroid = CentroidOf(cells);
        var label = PopupLabel(
            $"{word.ToUpperInvariant()} +{word.Length * (wave + 1)}", PopupInk, 15);
        SpawnOverlay(_popups, label, centroid, WordPopupMs, WordPopupRise);
    }

    /// <summary>Spawns the combo banner (<c>COMBO ×N</c>) dead center on the board, fading in place.</summary>
    public void ShowComboBanner(int wave)
    {
        var label = PopupLabel($"COMBO ×{wave + 1}", BannerInk, 18);
        SpawnOverlay(_popups, label, Center(), ComboBannerMs, rise: 0);
    }

    /// <summary>The score-record flash: <c>NEW BEST!</c> dead center; survives the move's playback.</summary>
    public void ShowNewBestBanner()
    {
        var label = PopupLabel("NEW BEST!", PopupInk, 20);
        SpawnOverlay(_banners, label, Center(), NewBestBannerMs, rise: 0);
    }

    /// <summary>The dead-board round summary, below the board's center so it never covers a new-best flash.</summary>
    public void ShowRoundOverBanner(string headline, string summary)
    {
        var label = PopupLabel($"{headline}\n{summary}", BannerInk, 14);
        SpawnOverlay(_banners, label, (Center().X, Center().Y + HeightRequest / 5), RoundOverBannerMs, rise: 0);
    }

    private (double X, double Y) Center() => (WidthRequest / 2, HeightRequest / 2);

    /// <summary>The dip centroid of a word's removed cells — where its popup spawns.</summary>
    private static (double X, double Y) CentroidOf(IEnumerable<TilePos> cells)
    {
        double x = 0, y = 0;
        var count = 0;
        foreach (var (row, col) in cells)
        {
            var (px, py) = TileVisual.PositionOf(row, col);
            x += px + TileVisual.CellSize / 2;
            y += py + TileVisual.CellSize / 2;
            count++;
        }

        return count == 0 ? (0, 0) : (x / count, y / count);
    }

    private static Label PopupLabel(string text, Color ink, double fontSize) => new()
    {
        Text = text,
        TextColor = ink,
        FontSize = fontSize,
        FontAttributes = FontAttributes.Bold,
        InputTransparent = true,
        HorizontalTextAlignment = TextAlignment.Center,
        LineBreakMode = LineBreakMode.WordWrap,
    };

    /// <summary>Spawn core: measure, center on the point, add on top, track, retire when done.</summary>
    private void SpawnOverlay(List<Label> track, Label overlay, (double X, double Y) center, int durationMs, double rise)
    {
        var size = overlay.Measure(double.PositiveInfinity, double.PositiveInfinity).Request;
        SetLayoutBounds((IView)overlay, new Rect(
            center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height));
        Children.Add(overlay);
        track.Add(overlay);
        _ = RetireWhenDoneAsync(track, overlay, durationMs, rise);
    }

    /// <summary>The overlay's self-retirement: play the float-and-fade, then untrack.</summary>
    private async Task RetireWhenDoneAsync(List<Label> track, Label overlay, int durationMs, double rise)
    {
        if (durationMs > 0)
        {
            await Task.WhenAll(
                overlay.TranslateTo(0, -rise, (uint)durationMs),
                overlay.FadeTo(0, (uint)durationMs));
        }

        RemoveFrom(track, overlay);
    }

    /// <summary>Takes one overlay off the view and out of its tracking list; no-op for unknown overlays.</summary>
    private void RemoveFrom(List<Label> track, Label overlay)
    {
        if (!track.Remove(overlay))
            return;

        overlay.CancelAnimations();
        Children.Remove(overlay);
    }

    /// <summary>Removes every popup instantly — skip-taps, the end of every playback, and re-renders.</summary>
    public void ClearPopups()
    {
        while (_popups.Count > 0)
            RemoveFrom(_popups, _popups[0]);
    }

    /// <summary>Removes every banner instantly — only the wholesale re-render does this.</summary>
    public void ClearBanners()
    {
        while (_banners.Count > 0)
            RemoveFrom(_banners, _banners[0]);
    }

    private static bool IsAdjacent((int Row, int Col) a, (int Row, int Col) b) =>
        Math.Abs(a.Row - b.Row) + Math.Abs(a.Col - b.Col) == 1;
}
