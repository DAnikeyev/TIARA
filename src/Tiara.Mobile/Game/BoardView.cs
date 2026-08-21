using Tiara.Core;

namespace Tiara.Mobile.Game;

/// <summary>
/// The board surface (Step 20; trail input since the <c>word-trail</c> branch): one
/// <see cref="TileVisual"/> per tile of a <see cref="Board"/> in an
/// <see cref="AbsoluteLayout"/>, plus a checkerboard backdrop and floating popups —
/// the MAUI twin of the WPF BoardControl. Input is drag-to-trace: a press on a tile
/// starts a trail, moves extend it — aiming from the trail-end tile's center through
/// eight equal 45° sectors, with backtracking by stepping onto the previous tile —
/// and the release submits the traced path; a tap while input is locked
/// fast-forwards the running move instead.
/// </summary>
public sealed class BoardView : AbsoluteLayout
{
    private static readonly Color BoardBackground = Color.FromArgb("#1B1F27");
    private static readonly Color BackdropEven = Color.FromArgb("#262C37");
    private static readonly Color BackdropOdd = Color.FromArgb("#2A3140");
    private static readonly Color PopupInk = Color.FromArgb("#FFD966");
    private static readonly Color BannerInk = Colors.White;

    /// <summary>Lifetime of a word popup (rise + fade), in ms.</summary>
    private const int WordPopupMs = 700;

    /// <summary>How far a word popup floats up, in dip.</summary>
    private const double WordPopupRise = 40;

    /// <summary>Lifetime of the "New best!" banner, in ms.</summary>
    private const int NewBestBannerMs = 1600;

    /// <summary>Lifetime of the dead-board round summary banner, in ms.</summary>
    private const int RoundOverBannerMs = 5000;

    /// <summary>Hint/rejection flash rhythm: pulse count × pulse duration, in ms.</summary>
    private const int HintPulses = 3;

    private const int HintPulseMs = 200;

    /// <summary>
    /// How far (in cells) from the trail-end tile's center a drag must reach before a
    /// step activates — past the tile edge, with margin that also prevents
    /// step/backtrack bounce. Same value as the WPF view.
    /// </summary>
    private const double StepActivationCells = 0.6;

    /// <summary>
    /// Axis-offset ratio (shorter ÷ longer) at which a drag counts as diagonal:
    /// √2 − 1 = tan 22.5°, eight equal sectors around the tile center — a diagonal is
    /// exactly as wide a target as an orthogonal step (the trail-04 aiming fix).
    /// </summary>
    private static readonly double DiagonalSectorRatio = Math.Sqrt(2) - 1;

    private readonly Dictionary<int, TileVisual> _tilesById = new();
    private readonly List<Label> _popups = new();
    private readonly List<Label> _banners = new();
    private readonly List<(int Row, int Col)> _trail = new();

    private Board? _board;
    private bool _trailActive;

    /// <summary>Generation of the running hint flash; bumping it retires the pulse loop early.</summary>
    private int _hintRun;

    public BoardView()
    {
        BackgroundColor = BoardBackground;
        IsClippedToBounds = true;
        Player = new MobileAnimationPlayer(this);

        // Trail input is board-level: the pointer stream over the whole surface drives
        // tracing, so the tiles themselves never grab gestures.
        var pointer = new PointerGestureRecognizer();
        pointer.PointerPressed += (_, e) => OnPointerPressed(e);
        pointer.PointerMoved += (_, e) => OnPointerMoved(e);
        pointer.PointerReleased += (_, e) => OnPointerReleased(e);
        pointer.PointerExited += (_, _) => OnPointerReleased(default);
        GestureRecognizers.Add(pointer);
    }

    /// <summary>The player released a traced path — the cells, in trace order.</summary>
    public event Action<IReadOnlyList<(int Row, int Col)>>? TrailSubmitted;

    /// <summary>The player that animates engine event logs on this board.</summary>
    public MobileAnimationPlayer Player { get; }

    /// <summary>Whether diagonal trail steps are allowed — the live config's diagonal rule.</summary>
    public bool DiagonalStepsAllowed { get; set; } = true;

    private bool _isInputLocked;

    /// <summary>
    /// While true board input is reduced to skip-taps — the game page holds this
    /// around animated playback and compositions. Setting it cancels an in-progress
    /// trail (a half-traced drag dies with the lock) and retires a running hint flash.
    /// </summary>
    public bool IsInputLocked
    {
        get => _isInputLocked;
        set
        {
            _isInputLocked = value;
            if (value)
            {
                _hintRun++;
                CancelTrail();
            }
        }
    }

    /// <summary>The board this view last rendered (read-only diagnostic).</summary>
    public Board? Board => _board;

    /// <summary>The trail being traced right now, in trace order (read-only diagnostic; empty while idle).</summary>
    public IReadOnlyList<(int Row, int Col)> CurrentTrail => _trail.ToList();

    /// <summary>Snapshot of all live tile visuals (diagnostics; skip fast-forwards them).</summary>
    public IReadOnlyList<TileVisual> Tiles => _tilesById.Values.ToList();

    /// <summary>The view of a tile id, or null when no such tile is on the board.</summary>
    public TileVisual? TileById(int tileId) => _tilesById.TryGetValue(tileId, out var view) ? view : null;

    /// <summary>The view currently occupying a cell — falls and spawns find their tiles by cell.</summary>
    public TileVisual? TileAt(int row, int col) =>
        _tilesById.Values.FirstOrDefault(v => v.Row == row && v.Col == col);

    /// <summary>
    /// Full re-render: the checkerboard backdrop, then one <see cref="TileVisual"/> per
    /// non-empty cell, a fresh (empty) trail, and the view sized to the board. Only
    /// called when the board is replaced wholesale (start, restart, shuffle, settings).
    /// </summary>
    public void RenderBoard(Board board)
    {
        ArgumentNullException.ThrowIfNull(board);

        ClearPopups();
        ClearBanners(); // the round-over banner dies with the board it summarized
        _board = board;
        _trailActive = false;
        _trail.Clear();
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

    /// <summary>Creates a tile visual at (row, col), tracked by id; input is board-level.</summary>
    public TileVisual CreateTile(int tileId, char letter, int row, int col)
    {
        var view = new TileVisual(tileId, letter);
        SetLayoutBounds((IView)view, new Rect(0, 0, TileVisual.CellSize, TileVisual.CellSize));
        view.SetCell(row, col);
        _tilesById[tileId] = view;
        Children.Add(view);
        return view;
    }

    // ---- trail input ------------------------------------------------------------

    private void OnPointerPressed(PointerEventArgs e)
    {
        if (IsInputLocked)
        {
            // A tap anywhere mid-animation fast-forwards the move instead of tracing.
            Player.RequestSkip();
            return;
        }

        if (PositionToCell(e.GetPosition(this)) is not { } cell)
            return;

        CancelTrail();
        _trail.Add(cell);
        _trailActive = true;
        HighlightTrailCell(cell, on: true);
    }

    private void OnPointerMoved(PointerEventArgs e)
    {
        if (!_trailActive || IsInputLocked || e.GetPosition(this) is not { } position)
            return;

        ExtendTrail(position);
    }

    private void OnPointerReleased(PointerEventArgs? e)
    {
        if (!_trailActive)
            return;

        _trailActive = false;
        var path = _trail.ToList();
        ClearTrailHighlight();
        _trail.Clear();

        if (path.Count > 0)
            TrailSubmitted?.Invoke(path);
    }

    /// <summary>
    /// Trail extension rule: the pointer aims from the trail-end tile's center — its
    /// offset falls into one of eight equal 45° sectors (<see cref="StepFromPoint"/>),
    /// and that sector's neighbor joins when not yet visited; stepping back onto the
    /// previous tile backtracks instead.
    /// </summary>
    private void ExtendTrail(Point position)
    {
        if (_trail.Count == 0 || StepFromPoint(position, _trail[^1]) is not { } target)
            return;

        var last = _trail[^1];
        if (_trail.Count >= 2 && target == _trail[^2])
        {
            // Backtrack: un-light the tail and step back onto it.
            HighlightTrailCell(last, on: false);
            _trail.RemoveAt(_trail.Count - 1);
            return;
        }

        if (_trail.Contains(target))
            return; // no revisits beyond the immediate backtrack

        _trail.Add(target);
        HighlightTrailCell(target, on: true);
    }

    /// <summary>
    /// The neighbor of <paramref name="anchor"/> the pointer is aiming at, or null
    /// while it stays within <see cref="StepActivationCells"/> of the anchor's
    /// center, or when the aimed neighbor is not a steppable tile (edge of the
    /// board, empty cell). Both axis offsets pass one activation gate and one sector
    /// decision together, so there is no race between "crossed this edge first" and
    /// "crossed that one" — the reason diagonals used to lose to every orthogonal
    /// neighbor.
    /// </summary>
    private (int Row, int Col)? StepFromPoint(Point position, (int Row, int Col) anchor)
    {
        if (_board is null)
            return null;

        var dx = position.X - (anchor.Col + 0.5) * TileVisual.CellSize;
        var dy = position.Y - (anchor.Row + 0.5) * TileVisual.CellSize;

        var ax = Math.Abs(dx);
        var ay = Math.Abs(dy);
        var along = Math.Max(ax, ay);
        if (along < StepActivationCells * TileVisual.CellSize)
            return null;

        var diagonal = DiagonalStepsAllowed && Math.Min(ax, ay) >= along * DiagonalSectorRatio;
        var row = anchor.Row + (diagonal || ay > ax ? Math.Sign(dy) : 0);
        var col = anchor.Col + (diagonal || ax >= ay ? Math.Sign(dx) : 0);

        if (row < 0 || col < 0 || row >= _board.Size || col >= _board.Size
            || _board[row, col] is null)
            return null;

        return (row, col);
    }

    /// <summary>The cell under a board point, or null when outside the board / over an empty cell.</summary>
    private (int Row, int Col)? PositionToCell(Point? point)
    {
        if (_board is null || point is not { } p || p.X < 0 || p.Y < 0)
            return null;

        var col = (int)(p.X / TileVisual.CellSize);
        var row = (int)(p.Y / TileVisual.CellSize);

        if (row >= _board.Size || col >= _board.Size || _board[row, col] is null)
            return null;

        return (row, col);
    }

    /// <summary>Drops an in-progress trail without submitting it (input lock, re-render).</summary>
    public void CancelTrail()
    {
        _trailActive = false;
        ClearTrailHighlight();
        _trail.Clear();
    }

    private void HighlightTrailCell((int Row, int Col) cell, bool on)
    {
        if (TileAt(cell.Row, cell.Col) is { } view)
            view.ApplySelected(on);
    }

    private void ClearTrailHighlight()
    {
        foreach (var cell in _trail)
            HighlightTrailCell(cell, on: false);
    }

    // ---- hints, rejections and overlays -----------------------------------------

    /// <summary>
    /// The Hint flash: pulses the traced cells of an engine-solved word — fire and
    /// forget, never locking input and never touching engine state. The run is
    /// generation-guarded: a newer hint, a re-render or the input lock retires a
    /// running flash before its next pulse.
    /// </summary>
    public async Task ShowHintFlash(IReadOnlyList<TilePos> path)
    {
        var run = ++_hintRun; // also retires any flash still running
        var views = path
            .Select(p => TileAt(p.Row, p.Col))
            .Where(v => v is not null)
            .Select(v => v!)
            .ToList();
        if (views.Count == 0)
            return; // defensive: the page only calls this with engine-verified cells

        for (var pulse = 0; pulse < HintPulses; pulse++)
        {
            if (run != _hintRun || IsInputLocked)
                return;

            await Task.WhenAll(views.Select(v => v.HintPulse(1, HintPulseMs)));
        }
    }

    /// <summary>
    /// The rejection flash: an invalid trail's tiles pulse red once, then return to
    /// their resting look — the mobile twin of the WPF rejection flash.
    /// </summary>
    public async Task ShowRejectionFlash(IReadOnlyList<TilePos> path)
    {
        var views = path
            .Select(p => TileAt(p.Row, p.Col))
            .Where(v => v is not null)
            .Select(v => v!)
            .ToList();

        await Task.WhenAll(views.Select(v => v.RejectPulse(HintPulseMs)));
    }

    /// <summary>
    /// Adopts letter changes the engine made in place — only a shuffle does this. The
    /// shuffle's event log carries no letter information, so the page calls this between
    /// <see cref="WordTrailEngine.Shuffle"/> and updating the status: live visuals show
    /// their possibly-new letters with the flourish.
    /// </summary>
    public void SyncTileLetters(Board board)
    {
        ArgumentNullException.ThrowIfNull(board);

        var lettersById = board.Cells.ToDictionary(cell => cell.Tile.Id, cell => cell.Tile.Letter);
        foreach (var view in _tilesById.Values)
        {
            if (lettersById.TryGetValue(view.TileId, out var letter) && letter != view.Letter)
                _ = view.SetLetterWithFlourish(letter); // fire and forget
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
    public void ShowWordPopup(string word, IEnumerable<TilePos> cells)
    {
        var centroid = CentroidOf(cells);
        var label = PopupLabel($"{word.ToUpperInvariant()} +{word.Length}", PopupInk, 15);
        SpawnOverlay(_popups, label, centroid, WordPopupMs, WordPopupRise);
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
}
