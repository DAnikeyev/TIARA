using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// The board surface (word-trail branch): renders one <see cref="TileView"/> per tile
/// of a <see cref="Core.Board"/> — kept in a dictionary keyed by tile id — and
/// translates pointer input into <see cref="TrailSubmitted"/>. The player presses on
/// a tile, drags through 8-adjacent tiles (diagonals included unless
/// <see cref="DiagonalStepsAllowed"/> is off) to trace a word, and releases to
/// submit; stepping back onto the previous tile backtracks one step. Mouse and touch
/// drive the same trail logic.
/// </summary>
/// <remarks>
/// The board is only fully re-rendered on Restart/Shuffle/settings changes
/// (<see cref="RenderBoard"/>); during a move the <see cref="Player"/>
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
/// <remarks>
/// Step 12 adds the selection affordance and the hint flash: while a tile is
/// selected (and input unlocked) every in-bounds orthogonal neighbor cell of the
/// selection gets a soft golden outline (<see cref="UpdateAffordances"/> — pure
/// decoration, never hit-testable, cleared on deselect/move/lock), and
/// <see cref="ShowHintPulse"/> flashes a valid swap's two tiles with repeated glow
/// pulses — fire-and-forget, never locking input, and generation-guarded so it can
/// never race a move's own glow animations.
/// </remarks>
/// <remarks>
/// Step 14 adds the long-lived banners (<see cref="ShowNewBestBanner"/>,
/// <see cref="ShowRoundOverBanner"/>): built from the same
/// <see cref="PopupLabel"/> machinery (measure → center → track → self-retire),
/// but tracked separately from the move popups, because their dismissal policy
/// differs — a banner must survive the end of the move's playback (it is spawned
/// from <c>MoveFinished</c>, whose playback-finally sweeps the popups) and a skip
/// click (the impatient player still deserves the summary). Only the wholesale
/// re-render of <see cref="RenderBoard"/> — restart, shuffle, settings — clears
/// banners (<see cref="ClearBanners"/>), which is exactly the "dismissed by any
/// restart/shuffle" contract.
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

    /// <summary>Lifetime of the "New best!" banner (Step 14), in ms — longer than a
    /// combo flash, short enough to clear before the next record.</summary>
    private const int NewBestBannerMs = 1600;

    /// <summary>Lifetime of the dead-board round summary banner (Step 14), in ms —
    /// generous, since it is the round's closing moment; the next re-render (restart/
    /// shuffle) clears it earlier when the player moves on.</summary>
    private const int RoundOverBannerMs = 5000;

    /// <summary>Hint flash rhythm (Step 12): pulse count × pulse duration, in ms.</summary>
    private const int HintPulses = 3;

    /// <summary>See <see cref="HintPulses"/>.</summary>
    private const int HintPulseMs = 200;

    /// <summary>Stroke of the swap-target outline — soft gold, echoing the selection color.</summary>
    private static readonly Brush AffordanceStroke = Frozen(new SolidColorBrush(Color.FromArgb(0xA6, 0xE8, 0xB4, 0x4D)));

    /// <summary>Faint gold tint inside the swap-target outline, so the cell reads as "open".</summary>
    private static readonly Brush AffordanceFill = Frozen(new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xD9, 0x66)));

    private readonly Dictionary<int, TileView> _tilesById = new();

    /// <summary>
    /// Cell→view index (Step 21): kept current through each view's
    /// <see cref="TileView.CellChanged"/> so <see cref="TileAt"/> is a dictionary hit
    /// instead of a scan over every view — the swap/hint lookups used to cost O(views)
    /// each, which a 20×20 board's cascades felt. A cell is claimed by whoever moved
    /// into it last; a view leaving its old cell only clears the slot when it still
    /// owns it (two views trade cells in one swap without fighting over entries).
    /// </summary>
    private readonly Dictionary<(int Row, int Col), TileView> _tilesByCell = new();

    /// <summary>The live popup overlays (word popups, combo banner); empty while idle.</summary>
    private readonly List<PopupLabel> _popups = new();

    /// <summary>
    /// The live banners (Step 14: "New best!", round-over summary) — same visuals as
    /// popups, but they outlive a move's playback and are swept only by the wholesale
    /// re-render (<see cref="ClearBanners"/>).
    /// </summary>
    private readonly List<PopupLabel> _banners = new();

    /// <summary>The swap-target outlines currently on the canvas, with their cells.</summary>
    private readonly List<(int Row, int Col, Border Outline)> _affordances = new();

    private Board? _board;
    private TilePos? _selected;

    /// <summary>Generation of the running hint flash; bumping it retires the pulse loop early.</summary>
    private int _hintRun;

    /// <summary>The player that animates engine event logs on this board.</summary>
    public AnimationPlayer Player { get; }

    private bool _isInputLocked;

    /// <summary>
    /// While true board input is reduced to skip-clicks — the window holds this around
    /// animated playback. Setting it also clears the swap-target outlines (a move is
    /// starting; they come back on unlock if a selection somehow survived) and retires
    /// a running hint flash, whose pulses must never interleave with a move's own glow
    /// animations.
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
        ClearBanners(); // the round-over banner dies with the board it summarized
        _board = board;
        _selected = null;
        _trail.Clear(); // a half-traced drag dies with the board it was tracing on
        _trailActive = false;
        _affordances.Clear(); // Children.Clear() below takes the outlines off the canvas
        _hintRun++; // views are about to be discarded — a running hint flash retires

        Children.Clear();
        _tilesById.Clear();
        _tilesByCell.Clear();

        Width = Height = board.Size * TileView.CellSize;

        RenderBackdrop(board);

        foreach (var (row, col, tile) in board.Cells)
        {
            var view = new TileView(tile.Id, tile.Letter);
            TrackView(view, row, col);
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

    /// <summary>
    /// Clears any leftover selection highlight (playback start, restarts, shuffles).
    /// Trail mode keeps no selection — this exists for the animation player's
    /// playback-start cleanup and is a no-op unless a highlight leaked.
    /// </summary>
    public void ClearSelection()
    {
        if (_selected is not { } previous)
            return;

        if (TileAt(previous.Row, previous.Col) is { } view)
            view.ApplySelected(false);
        _selected = null;
        UpdateAffordances();
    }

    /// <summary>The selected cell, or null — read-only snapshot (assertions, diagnostics).</summary>
    public TilePos? SelectedCell => _selected;

    /// <summary>
    /// The cells currently outlined as swap targets — read-only snapshot
    /// (assertions, diagnostics); exactly the in-bounds orthogonal neighbors of
    /// <see cref="SelectedCell"/> while a selection exists and input is unlocked.
    /// </summary>
    public IReadOnlyList<(int Row, int Col)> AffordanceCells =>
        _affordances.Select(a => (a.Row, a.Col)).ToList();

    /// <summary>
    /// Swap-target affordance (Step 12): while a tile is selected and input is not
    /// locked, every in-bounds orthogonal neighbor cell of the selection carries a
    /// soft golden outline on top of everything — showing where a swap can go.
    /// The outlines are pure decoration (<c>IsHitTestVisible</c> false, positioned
    /// by pure cell math), so they can never intercept mouse input or disturb
    /// <see cref="CellFromPoint"/>. Rebuilt from scratch on every selection or lock
    /// change; cleared by deselection, any move and the input lock.
    /// </summary>
    private void UpdateAffordances()
    {
        foreach (var (_, _, outline) in _affordances)
            Children.Remove(outline);
        _affordances.Clear();

        if (_selected is not { } selected || _board is null || IsInputLocked)
            return;

        foreach (var (row, col) in NeighborsOf(selected))
        {
            var outline = new Border
            {
                Width = TileView.CellSize,
                Height = TileView.CellSize,
                CornerRadius = new CornerRadius(10),
                BorderBrush = AffordanceStroke,
                BorderThickness = new Thickness(1.5),
                Background = AffordanceFill,
                IsHitTestVisible = false,
            };
            SetLeft(outline, col * TileView.CellSize);
            SetTop(outline, row * TileView.CellSize);
            _affordances.Add((row, col, outline));
            Children.Add(outline);
        }
    }

    /// <summary>The in-bounds orthogonal neighbors of a cell — where a swap could take the selected tile.</summary>
    private IEnumerable<(int Row, int Col)> NeighborsOf(TilePos cell)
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
    /// The Hint flash (Step 12): pulses the two tiles of an engine-verified valid
    /// swap (<see cref="HintPulses"/> × <see cref="HintPulseMs"/> ms, both tiles in
    /// lock-step) — fire-and-forget, never locking input and never touching engine
    /// state. The run is generation-guarded: a newer hint, a re-render or the input
    /// lock retires a running flash before its next pulse, so a hint never issues a
    /// glow into a move's own glow animations (everything here runs on the UI
    /// thread, so the check-then-pulse step cannot interleave with a move starting).
    /// </summary>
    public async Task ShowHintPulse((int Row, int Col) a, (int Row, int Col) b)
    {
        var run = ++_hintRun; // also retires any flash still running
        var viewA = TileAt(a.Row, a.Col);
        var viewB = TileAt(b.Row, b.Col);
        if (viewA is null || viewB is null)
            return; // defensive: the window only calls this with engine-verified cells

        for (var pulse = 0; pulse < HintPulses; pulse++)
        {
            if (run != _hintRun || IsInputLocked)
                return;

            await Task.WhenAll(viewA.HintPulse(1, HintPulseMs), viewB.HintPulse(1, HintPulseMs));
        }
    }

    /// <summary>
    /// The Hint flash, word-trail edition: pulses every tile of an engine-solved
    /// word's path in lock-step — same generation guard, same fire-and-forget
    /// contract as <see cref="ShowHintPulse"/>.
    /// </summary>
    public async Task ShowHintPathPulse(IReadOnlyList<TilePos> path)
    {
        var run = ++_hintRun;
        var views = path
            .Select(p => TileAt(p.Row, p.Col))
            .Where(v => v is not null)
            .Select(v => v!)
            .ToList();
        if (views.Count == 0)
            return;

        for (var pulse = 0; pulse < HintPulses; pulse++)
        {
            if (run != _hintRun || IsInputLocked)
                return;

            await Task.WhenAll(views.Select(v => v.HintPulse(1, HintPulseMs)));
        }
    }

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

    /// <summary>
    /// The view currently occupying a cell — swaps find their two tiles by their
    /// pre-move cells. A dictionary hit on the cell index (Step 21); a view is
    /// indexed by its target cell the moment a move starts, exactly the cell
    /// <see cref="TileView.Row"/>/<see cref="TileView.Col"/> always reported.
    /// </summary>
    internal TileView? TileAt(int row, int col) =>
        _tilesByCell.TryGetValue((row, col), out var view) ? view : null;

    /// <summary>
    /// Registers a fresh view with both indexes: the id map, the cell map, and the
    /// <see cref="TileView.CellChanged"/> hook that keeps the cell map current as the
    /// animation player moves the view around.
    /// </summary>
    private void TrackView(TileView view, int row, int col)
    {
        SetLeft(view, 0);
        SetTop(view, 0);
        view.SetCell(row, col);
        view.CellChanged += OnViewCellChanged;
        _tilesById[view.TileId] = view;
        _tilesByCell[(row, col)] = view;
    }

    /// <summary>
    /// The <see cref="TileView.CellChanged"/> handler: the view releases its old cell
    /// (only when the slot still points at it — a swap's two views trade cells) and
    /// claims the new one.
    /// </summary>
    private void OnViewCellChanged(TileView view, int oldRow, int oldCol, int newRow, int newCol)
    {
        if (_tilesByCell.TryGetValue((oldRow, oldCol), out var occupant) && occupant == view)
            _tilesByCell.Remove((oldRow, oldCol));
        _tilesByCell[(newRow, newCol)] = view;
    }

    /// <summary>Creates a spawned tile's view already placed at (row, col) and tracked by id.</summary>
    internal TileView CreateTile(int tileId, char letter, int row, int col)
    {
        var view = new TileView(tileId, letter);
        TrackView(view, row, col);
        Children.Add(view);
        return view;
    }

    /// <summary>Takes a removed tile's view off the canvas and out of both indexes; no-op for unknown ids.</summary>
    internal void RemoveTile(int tileId)
    {
        if (_tilesById.Remove(tileId, out var view))
        {
            view.CellChanged -= OnViewCellChanged;
            if (_tilesByCell.TryGetValue((view.Row, view.Col), out var occupant) && occupant == view)
                _tilesByCell.Remove((view.Row, view.Col));
            Children.Remove(view);
        }
    }

    /// <summary>Snapshot of the live popup overlays (assertions, tests).</summary>
    public IReadOnlyList<PopupLabel> Popups => _popups.ToList();

    /// <summary>Snapshot of the live banners (assertions, tests) — the Step 14 new-best and round-over overlays.</summary>
    public IReadOnlyList<PopupLabel> Banners => _banners.ToList();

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
    /// The Step 14 score-record flash: <c>NEW BEST!</c> dead center on the board,
    /// fading in place over <see cref="NewBestBannerMs"/>. Tracked as a banner, so
    /// it survives the end of the recording move's playback and is cleared only by
    /// the next wholesale re-render.
    /// </summary>
    public PopupLabel ShowNewBestBanner() =>
        ShowBanner(PopupLabel.NewBest(), new Point(Width / 2, Height / 2), NewBestBannerMs);

    /// <summary>
    /// The Step 14 dead-board round summary: a two-line banner (headline over the
    /// closing numbers) below the board's center, fading over
    /// <see cref="RoundOverBannerMs"/> or swept by the next re-render — whichever
    /// comes first. Placed low so it never covers a "New best!" banner earned by the
    /// same final move.
    /// </summary>
    public PopupLabel ShowRoundOverBanner(string headline, string summary) =>
        ShowBanner(PopupLabel.RoundOver(headline, summary),
            new Point(Width / 2, Height / 2 + Height / 5), RoundOverBannerMs);

    /// <summary>
    /// The shared spawn path: measure, center on <paramref name="center"/>, add on top
    /// of everything else, track — then play the popup's life and take it off again
    /// when the animation (or a sweep) is done.
    /// </summary>
    private PopupLabel ShowPopup(PopupLabel popup, Point center, int durationMs, double risePx) =>
        SpawnOverlay(_popups, popup, center, durationMs, risePx);

    /// <summary>The banner spawn path — identical mechanics, separate tracking (see <see cref="_banners"/>).</summary>
    private PopupLabel ShowBanner(PopupLabel banner, Point center, int durationMs) =>
        SpawnOverlay(_banners, banner, center, durationMs, risePx: 0);

    /// <summary>Spawn core shared by popups and banners: measure, center, add, track, retire.</summary>
    private PopupLabel SpawnOverlay(List<PopupLabel> track, PopupLabel overlay, Point center, int durationMs, double risePx)
    {
        overlay.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        SetLeft(overlay, center.X - overlay.DesiredSize.Width / 2);
        SetTop(overlay, center.Y - overlay.DesiredSize.Height / 2);
        Children.Add(overlay);
        track.Add(overlay);
        _ = RetireWhenDoneAsync(track, overlay, durationMs, risePx);
        return overlay;
    }

    /// <summary>
    /// The overlay's self-retirement: wait out the float-and-fade (animations tick on
    /// the dispatcher, so this resumes on the UI thread), then untrack. If a sweep
    /// removed the overlay meanwhile, the removal is simply a no-op.
    /// </summary>
    private async Task RetireWhenDoneAsync(List<PopupLabel> track, PopupLabel overlay, int durationMs, double risePx)
    {
        await overlay.PlayAsync(durationMs, risePx);
        RemoveFrom(track, overlay);
    }

    /// <summary>
    /// Takes one popup off the canvas and out of the tracking list, stopping any
    /// still-running clocks; no-op for unknown (already removed) popups.
    /// </summary>
    internal void RemovePopup(PopupLabel popup) => RemoveFrom(_popups, popup);

    /// <summary>The shared removal: untrack, fast-forward any live clocks, take off the canvas.</summary>
    private void RemoveFrom(List<PopupLabel> track, PopupLabel overlay)
    {
        if (!track.Remove(overlay))
            return;

        overlay.FastForward(); // an overlay removed mid-flight must not keep a live clock
        Children.Remove(overlay);
    }

    /// <summary>
    /// Removes every popup instantly — the skip-click/cancel path, the end of every
    /// playback (a popup never survives its move), and the wholesale re-render.
    /// Banners are deliberately untouched: see <see cref="ClearBanners"/>.
    /// </summary>
    internal void ClearPopups()
    {
        while (_popups.Count > 0)
            RemoveFrom(_popups, _popups[0]);
    }

    /// <summary>
    /// Removes every banner instantly — the banners' dismissal path, called from the
    /// wholesale re-render (<see cref="RenderBoard"/>): a restart, shuffle or
    /// settings change retires any live "New best!" or round-over summary.
    /// </summary>
    internal void ClearBanners()
    {
        while (_banners.Count > 0)
            RemoveFrom(_banners, _banners[0]);
    }

    /// <summary>
    /// Word-trail input (branch <c>word-trail</c>): press on a tile, drag through
    /// 8-adjacent tiles to trace a word, release to submit. Moving back onto the
    /// previous tile backtracks one step. Touch and mouse drive the same trail logic —
    /// touch handlers are attached explicitly (which suppresses WPF's touch→mouse
    /// promotion for this element), so neither input double-fires.
    /// </summary>
    private readonly List<TilePos> _trail = new();

    /// <summary>Whether a trail drag is in progress (mouse or touch).</summary>
    private bool _trailActive;

    /// <summary>
    /// Whether diagonal steps may join a trail (from <see cref="GameConfig.AllowDiagonals"/>).
    /// Orthogonal-only trails stay visually honest — the engine would reject diagonal ones anyway.
    /// </summary>
    public bool DiagonalStepsAllowed { get; set; } = true;

    /// <summary>
    /// How far past the trail-end tile's center the pointer must travel before a step
    /// fires, in cell units (larger of the two axis offsets). Past the tile edge
    /// (0.5) with wobble margin; being above 0.5 also guarantees a fresh step can't
    /// immediately un-fire itself — after the step the pointer sits ≤ 1 − this from
    /// the new center, below the threshold, so no bounce.
    /// </summary>
    private const double StepActivationCells = 0.6;

    /// <summary>
    /// Axis-offset ratio (shorter ÷ longer) at which a drag counts as diagonal:
    /// √2 − 1 = tan 22.5°, eight equal sectors around the tile center. Containment
    /// hit-testing handed the orthogonal neighbors the whole edge strip and left
    /// diagonals only the exact corner point, so near-45° drags practically never
    /// reached one. Equal sectors make a diagonal exactly as wide a target as an
    /// orthogonal step.
    /// </summary>
    private static readonly double DiagonalSectorRatio = Math.Sqrt(2) - 1;

    /// <summary>The player released a traced path; empty trails are never submitted.</summary>
    public event EventHandler<TrailSubmittedEventArgs>? TrailSubmitted;

    /// <summary>The trail cells traced so far (assertions); empty while no drag is active.</summary>
    public IReadOnlyList<TilePos> CurrentTrail => _trail.ToList();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsInputLocked)
        {
            // A click anywhere mid-animation fast-forwards the move instead of tracing.
            Player.RequestSkip();
            return;
        }

        if (CellFromPoint(e.GetPosition(this)) is not { } cell)
            return;

        StartTrail(cell);
        CaptureMouse(); // keep receiving moves while the button is held
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_trailActive || IsInputLocked || e.LeftButton != MouseButtonState.Pressed)
            return;

        ExtendTrail(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_trailActive)
            return;

        if (IsMouseCaptured)
            ReleaseMouseCapture();
        SubmitTrail();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_trailActive)
            SubmitTrail(); // capture stolen (alt-tab, dialog) — treat as release
    }

    protected override void OnTouchDown(TouchEventArgs e)
    {
        base.OnTouchDown(e);
        if (IsInputLocked)
        {
            Player.RequestSkip();
            return;
        }

        if (CellFromPoint(e.GetTouchPoint(this).Position) is not { } cell)
            return;

        StartTrail(cell);
        CaptureTouch(e.TouchDevice);
        e.Handled = true;
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        base.OnTouchMove(e);
        if (!_trailActive || IsInputLocked)
            return;

        ExtendTrail(e.GetTouchPoint(this).Position);
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        base.OnTouchUp(e);
        if (!_trailActive)
            return;

        ReleaseTouchCapture(e.TouchDevice);
        SubmitTrail();
        e.Handled = true;
    }

    private void StartTrail(TilePos cell)
    {
        ClearTrailHighlight();
        _trail.Clear();
        _trail.Add(cell);
        _trailActive = true;
        HighlightTrailCell(cell, on: true);
    }

    /// <summary>
    /// Trail extension rule: the pointer aims from the trail-end tile's center — its
    /// offset falls into one of eight equal 45° sectors (<see cref="StepFromPoint"/>),
    /// and that sector's neighbor joins when not yet visited; stepping back onto the
    /// previous cell pops the trail's tail instead. Sector aim replaces literal cell
    /// containment, which made diagonals nearly unhittable: a drag at 45° crosses
    /// into an orthogonal neighbor's edge strip first, and that cell joined the
    /// trail before the pointer ever reached the diagonal.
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
            return;

        _trail.Add(target);
        HighlightTrailCell(target, on: true);
    }

    /// <summary>
    /// The neighbor of <paramref name="anchor"/> the pointer is aiming at, or null
    /// while it stays within <see cref="StepActivationCells"/> of the anchor's
    /// center, or when the aimed neighbor is not a steppable tile (edge of the
    /// board, empty cell). Both axis offsets pass one activation gate and one
    /// sector decision together, so there is no race between "crossed this edge
    /// first" and "crossed that one" — the reason diagonals used to lose to every
    /// orthogonal neighbor.
    /// </summary>
    private TilePos? StepFromPoint(Point position, TilePos anchor)
    {
        if (_board is null)
            return null;

        var dx = position.X - (anchor.Col + 0.5) * TileView.CellSize;
        var dy = position.Y - (anchor.Row + 0.5) * TileView.CellSize;

        var ax = Math.Abs(dx);
        var ay = Math.Abs(dy);
        var along = Math.Max(ax, ay);
        if (along < StepActivationCells * TileView.CellSize)
            return null;

        var diagonal = DiagonalStepsAllowed && Math.Min(ax, ay) >= along * DiagonalSectorRatio;
        var row = anchor.Row + (diagonal || ay > ax ? Math.Sign(dy) : 0);
        var col = anchor.Col + (diagonal || ax >= ay ? Math.Sign(dx) : 0);
        var target = new TilePos(row, col);

        if (target.Row < 0 || target.Col < 0 ||
            target.Row >= _board.Size || target.Col >= _board.Size ||
            _board[target.Row, target.Col] is null)
            return null;

        return target;
    }

    private void SubmitTrail()
    {
        _trailActive = false;
        var path = _trail.ToList();
        ClearTrailHighlight();
        _trail.Clear();

        if (path.Count > 0)
            TrailSubmitted?.Invoke(this, new TrailSubmittedEventArgs(path));
    }

    private void HighlightTrailCell(TilePos cell, bool on)
    {
        if (TileAt(cell.Row, cell.Col) is { } view)
            view.ApplySelected(on);
    }

    private void ClearTrailHighlight()
    {
        foreach (var cell in _trail)
            HighlightTrailCell(cell, on: false);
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

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}

/// <summary>Payload of <see cref="BoardControl.TrailSubmitted"/>: the traced cells, in trace order.</summary>
public sealed class TrailSubmittedEventArgs : EventArgs
{
    public TrailSubmittedEventArgs(IReadOnlyList<TilePos> path) => Path = path;

    /// <summary>The traced cells, in the order the player drew them.</summary>
    public IReadOnlyList<TilePos> Path { get; }
}
