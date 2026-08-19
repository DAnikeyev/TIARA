using System.Windows;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// Plays one engine move's event log as an animation sequence on its
/// <see cref="BoardControl"/> (Step 07): swaps slide, removals fade/shrink out,
/// survivors fall, spawns drop in from above the board — strictly in event order,
/// waves in parallel per event, one small gap between waves for readability.
/// Every helper returns a <see cref="Task"/> awaited on the UI thread; there are no
/// timers — sequencing is pure async/await over animation-completion tasks.
/// </summary>
/// <remarks>
/// The player is the source of truth for the board visuals while a move plays: it
/// tracks which view sits in which cell and mutates the canvas per event, never
/// re-reading the engine board mid-move (the engine is already at its final state
/// when playback begins). <see cref="RequestSkip"/> fast-forwards the current move:
/// running animations snap to their final values and the rest of the log applies
/// instantly. <see cref="Cancel"/> aborts playback entirely (Restart mid-animation).
/// Durations come from <see cref="Timings"/> (<see cref="GameConfig.AnimationMs"/>
/// in the app, shortened values in smoke tests).
/// </remarks>
/// <remarks>
/// Step 11 makes matches readable: each removal wave first flashes its tiles amber
/// (<see cref="TileView.Glow"/>), spawns one <see cref="PopupLabel"/> per distinct
/// word at the word's centroid (<c>WORD +points</c>), and combo waves flash the
/// centered <c>COMBO ×N</c> banner. Popups are fire-and-forget overlays on the
/// board; skip/cancel and the end of every playback sweep them
/// (<see cref="BoardControl.ClearPopups"/>), so none ever survives a move.
/// </remarks>
/// <remarks>
/// Step 18 adds the aging playback: each <see cref="TileMutated"/> re-letters its
/// tile with the shuffle flourish (<see cref="TileView.SetLetterWithFlourish"/>)
/// while one soft glow pulse marks which tile changed — no score, no popup, and
/// skip/cancel-safe like every other effect (a skip snaps the flourish to its end).
/// </remarks>
public sealed class AnimationPlayer
{
    /// <summary>The readability pause between waves (and between a swap and its revert), in ms.</summary>
    private const int WaveGapMs = 60;

    /// <summary>
    /// Step 18's mutation effect: the soft flash and the letter flourish run
    /// concurrently for this long, in ms — short enough to read as one "the tile
    /// changed" beat inside the wave gap.
    /// </summary>
    private const int MutationMs = 160;

    private readonly BoardControl _board;

    private TaskCompletionSource<bool>? _skipSignal;
    private bool _isPlaying;
    private bool _skipRequested;
    private bool _cancelled;
    private int _wave;

    /// <summary>Creates a player bound to its board; timings can be replaced later (e.g. from the engine config).</summary>
    public AnimationPlayer(BoardControl board, AnimationTimings? timings = null)
    {
        _board = board ?? throw new ArgumentNullException(nameof(board));
        Timings = timings ?? new AnimationTimings();
    }

    /// <summary>Effect durations; the window sets this from <see cref="GameConfig.AnimationMs"/>.</summary>
    public AnimationTimings Timings { get; set; }

    /// <summary>True while a move's log is being played; input stays locked for exactly this long.</summary>
    public bool IsPlaying => _isPlaying;

    /// <summary>Raised when a removal wave starts animating: the word text and its wave index (0-based).</summary>
    public event Action<string, int>? WordFormed;

    /// <summary>Raised on <see cref="WaveStarted"/>: the wave index (0 = first wave, 1+ = combo waves).</summary>
    public event Action<int>? WaveChanged;

    /// <summary>Raised on <see cref="MoveFinished"/> (the last event of every move): the move's summary.</summary>
    public event Action<MoveResult>? MoveCompleted;

    /// <summary>
    /// Plays the whole event log sequentially. Must not be re-entered while playing —
    /// the window's input lock guarantees a single move at a time; a second call throws.
    /// </summary>
    public async Task PlayAsync(IReadOnlyList<IEngineEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (_isPlaying)
            throw new InvalidOperationException("A move is already playing.");

        _isPlaying = true;
        _skipRequested = false;
        _cancelled = false;
        _skipSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _wave = 0;
        _board.ClearSelection();

        try
        {
            foreach (var evt in events)
            {
                if (_cancelled)
                    return;

                // A beat between waves and between a swap and its revert, so the player
                // can read what just happened (and a skip-click can land in it).
                if (evt is WaveStarted { Index: > 0 } or SwapReverted)
                    await Gap(WaveGapMs);

                if (_cancelled)
                    return;

                switch (evt)
                {
                    case SwapApplied swap:
                        await PlaySwap(swap.A, swap.B);
                        break;
                    case SwapReverted revert:
                        await PlaySwap(revert.A, revert.B); // a revert slides the same two tiles back
                        break;
                    case WaveStarted started:
                        _wave = started.Index;
                        WaveChanged?.Invoke(started.Index);
                        if (started.Index > 0 && !_skipRequested && !_cancelled)
                            _board.ShowComboBanner(started.Index); // combo waves get the centered flash
                        break;
                    case TilesRemoved removed:
                        await PlayRemoval(removed);
                        break;
                    case TilesFell fell:
                        await Task.WhenAll(fell.Moves.Select(PlayFall));
                        break;
                    case TilesSpawned spawned:
                        await PlaySpawns(spawned);
                        break;
                    case TileMutated mutated:
                        await PlayMutation(mutated);
                        break;
                    case WordApplied applied:
                        // The trail's word popup rides the removal wave that follows
                        // (PlayRemoval raises WordFormed and spawns the popup) —
                        // nothing to animate on this event itself.
                        break;
                    case WordRejected rejected:
                        await PlayRejection(rejected);
                        break;
                    case MoveFinished finished:
                        MoveCompleted?.Invoke(finished.Result);
                        break;
                }
            }
        }
        finally
        {
            _isPlaying = false;
            _skipSignal = null;
            _board.ClearPopups(); // no popup — however long its own life — survives its move's playback
        }
    }

    /// <summary>
    /// Skip-click: finishes the current move instantly. Running animations snap to
    /// their final values (via <see cref="TileView.FastForward"/>), pending gaps are
    /// dropped and the remaining events apply with zero duration.
    /// </summary>
    public void RequestSkip()
    {
        if (!_isPlaying)
            return;

        _skipRequested = true;
        _skipSignal?.TrySetResult(true);
        foreach (var view in _board.Tiles)
            view.FastForward();
        _board.ClearPopups(); // skip-click: overlays die with the fast-forward, not later
    }

    /// <summary>
    /// Aborts playback without finishing it (Restart/Shuffle re-render mid-animation):
    /// pending animations are resolved so awaits complete, and the play loop exits at
    /// its next cancellation check without touching the canvas again.
    /// </summary>
    public void Cancel()
    {
        _cancelled = true;
        RequestSkip();
    }

    /// <summary>Slides the two tiles of a swap (or a revert) into each other's cells, in parallel.</summary>
    private Task PlaySwap(TilePos a, TilePos b)
    {
        var viewA = _board.TileAt(a.Row, a.Col);
        var viewB = _board.TileAt(b.Row, b.Col);
        if (viewA is null || viewB is null)
            return Task.CompletedTask; // defensive: the engine log always covers existing tiles

        return Task.WhenAll(
            viewA.MoveTo(b.Row, b.Col, Effective(Timings.Swap), TileView.SwapEase),
            viewB.MoveTo(a.Row, a.Col, Effective(Timings.Swap), TileView.SwapEase));
    }

    /// <summary>
    /// Reports the wave's words and spawns each one's popup (<c>WORD +points</c>) at
    /// the word's centroid, then flashes all removed views amber (Step 11's glow),
    /// fades/shrinks them out in parallel and takes them off the canvas (dictionary
    /// included) once they are gone.
    /// </summary>
    private async Task PlayRemoval(TilesRemoved removed)
    {
        foreach (var wordTiles in removed.Tiles.GroupBy(t => t.Word))
        {
            WordFormed?.Invoke(wordTiles.Key, _wave);
            if (!_skipRequested && !_cancelled)
                _board.ShowWordPopup(wordTiles.Key, _wave, CentroidOf(wordTiles.Select(t => t.Pos)));
        }

        var views = removed.Tiles
            .Select(t => _board.TileById(t.TileId))
            .Where(v => v is not null)
            .Select(v => v!)
            .ToList();

        // The amber flash reads as "these tiles are the word" — then the fade takes them out.
        await Task.WhenAll(views.Select(v => v.Glow(Effective(TileView.GlowMs))));
        await Task.WhenAll(views.Select(v => v.FadeOut(Effective(Timings.Remove))));

        if (_cancelled)
            return; // a Restart tore the canvas down mid-fade; nothing left to remove

        foreach (var view in views)
            _board.RemoveTile(view.TileId);
    }

    /// <summary>
    /// The pixel centroid of a word's removed cells (each cell's center averaged) —
    /// where that word's popup spawns, right over the tiles that just cleared.
    /// </summary>
    private static Point CentroidOf(IEnumerable<TilePos> cells)
    {
        double x = 0, y = 0;
        var count = 0;
        foreach (var (row, col) in cells)
        {
            var corner = TileView.PositionOf(row, col);
            x += corner.X + TileView.CellSize / 2;
            y += corner.Y + TileView.CellSize / 2;
            count++;
        }

        return count == 0 ? new Point(0, 0) : new Point(x / count, y / count);
    }

    /// <summary>One fall: the surviving tile keeps its id, so its view slides down to the new row.</summary>
    private Task PlayFall(FallMove move) =>
        _board.TileById(move.TileId)?.MoveTo(move.ToRow, move.Col, Effective(Timings.Fall), TileView.FallEase)
            ?? Task.CompletedTask;

    /// <summary>
    /// Creates a view per spawned tile (already positioned above the board) and drops
    /// them all in parallel. Each column spawns a contiguous top block, so using the
    /// column's spawn count as the drop height makes the new tiles enter as one
    /// spaced column instead of a stack of overlapping tiles.
    /// </summary>
    private Task PlaySpawns(TilesSpawned spawned)
    {
        if (spawned.Tiles.Count == 0)
            return Task.CompletedTask;

        var spawnedPerColumn = spawned.Tiles
            .GroupBy(t => t.Col)
            .ToDictionary(g => g.Key, g => g.Count());

        var drops = new List<Task>(spawned.Tiles.Count);
        foreach (var tile in spawned.Tiles)
        {
            var dropHeight = spawnedPerColumn[tile.Col];
            var view = _board.CreateTile(tile.TileId, tile.Letter, tile.Row - dropHeight, tile.Col);
            drops.Add(view.DropIn(tile.Row, tile.Col, Effective(Timings.Spawn), dropHeight));
        }

        return Task.WhenAll(drops);
    }

    /// <summary>
    /// Step 18's aging effect: the mutating tile plays one soft glow pulse (the
    /// hint flash — the tile survives, so its resting look comes back afterwards)
    /// while its letter goes through the shuffle flourish, both concurrently. The
    /// event arrives right after its wave's spawns, so the beat reads as "this tile
    /// just changed". Skip- and cancel-safe like every effect: a duration of 0
    /// snaps the letter instantly, and a cancel never reaches the event at all.
    /// </summary>
    private async Task PlayMutation(TileMutated mutated)
    {
        var view = _board.TileById(mutated.TileId);
        if (view is null)
            return; // defensive: the engine log always references a live tile

        await Task.WhenAll(
            view.HintPulse(1, Effective(MutationMs)),
            view.SetLetterWithFlourish(mutated.NewLetter, Effective(MutationMs)));
    }

    /// <summary>
    /// Word-trail mode: the submitted trail is not a word. The traced views flash a
    /// red border for a readable beat (skippable like every gap), then go back to
    /// their normal look. The board itself is untouched by the engine.
    /// </summary>
    private async Task PlayRejection(WordRejected rejected)
    {
        var views = rejected.Path
            .Select(p => _board.TileAt(p.Row, p.Col))
            .Where(v => v is not null)
            .Select(v => v!)
            .ToList();
        if (views.Count == 0 || _skipRequested || _cancelled)
            return;

        foreach (var view in views)
            view.BorderBrush = RejectedBorder;
        await Gap(RejectedMs);
        foreach (var view in views)
            view.ApplySelected(false); // restores the normal fill/border pair
    }

    private const int RejectedMs = 300;

    private static readonly System.Windows.Media.Brush RejectedBorder = Frozen(
        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC0, 0x39, 0x2B)));

    private static System.Windows.Media.Brush Frozen(System.Windows.Media.Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>A duration that collapses to 0 once a skip was requested — remaining effects snap.</summary>
    private int Effective(int durationMs) => _skipRequested ? 0 : Math.Max(0, durationMs);

    /// <summary>
    /// Waits out a gap, but no longer than until the next skip: whichever comes first.
    /// The delay task is a fire-and-forget timer-free construct; abandoning it after a
    /// skip is harmless (it elapses 60 ms later and dies).
    /// </summary>
    private async Task Gap(int milliseconds)
    {
        if (_skipRequested || milliseconds <= 0)
            return;

        var signal = _skipSignal;
        if (signal is null)
            return;

        await Task.WhenAny(Task.Delay(milliseconds), signal.Task);
    }
}
