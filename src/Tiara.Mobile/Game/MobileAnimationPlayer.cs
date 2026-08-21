using Tiara.Core;

namespace Tiara.Mobile.Game;

/// <summary>
/// Plays one engine move's event log as an animation sequence on its
/// <see cref="BoardView"/> (Step 20; trail-mode events since the <c>word-trail</c>
/// branch) — the MAUI twin of the WPF AnimationPlayer: an accepted word flashes amber
/// then fades/shrink out, survivors fall, spawns drop in from above the board,
/// mutations re-letter with a flourish, a rejected trail pulses red — strictly in
/// event order, waves in parallel per event, one small gap between waves. Sequencing
/// is pure async/await over MAUI's animation tasks (no timers); every awaited
/// animation is raced against the skip signal, so a skip-tap unblocks the loop
/// immediately and the remaining events apply with zero duration.
/// </summary>
public sealed class MobileAnimationPlayer
{
    /// <summary>The readability pause between events, in ms.</summary>
    private const int WaveGapMs = 60;

    /// <summary>The mutation effect: the soft flash and the letter flourish run for this long, in ms.</summary>
    private const int MutationMs = 160;

    private readonly BoardView _board;

    private TaskCompletionSource<bool>? _skipSignal;
    private bool _isPlaying;
    private bool _skipRequested;
    private bool _cancelled;
    private int _wave;

    public MobileAnimationPlayer(BoardView board)
    {
        _board = board ?? throw new ArgumentNullException(nameof(board));
        Timings = new AnimationTimings();
    }

    /// <summary>Effect durations; the page sets this from <see cref="GameConfig.AnimationMs"/>.</summary>
    public AnimationTimings Timings { get; set; }

    /// <summary>True while a move's log is being played; input stays locked for exactly this long.</summary>
    public bool IsPlaying => _isPlaying;

    /// <summary>Raised when a word clears: the word text and its wave index (0-based; always 0 in trail mode).</summary>
    public event Action<string, int>? WordFormed;

    /// <summary>Raised on <see cref="WaveStarted"/>: the wave index (0 = first wave, 1+ = combo waves).</summary>
    public event Action<int>? WaveChanged;

    /// <summary>Raised on <see cref="MoveFinished"/>: the move's summary.</summary>
    public event Action<MoveResult>? MoveCompleted;

    /// <summary>
    /// Plays the whole event log sequentially. Must not be re-entered while playing —
    /// the page's input lock guarantees a single move at a time.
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
        _board.CancelTrail();

        try
        {
            foreach (var evt in events)
            {
                if (_cancelled)
                    return;

                // A beat between waves and between a swap and its revert, so the player
                // can read what just happened (and a skip-tap can land in it).
                if (evt is WaveStarted { Index: > 0 } or SwapReverted)
                    await Gap(WaveGapMs);

                if (_cancelled)
                    return;

                switch (evt)
                {
                    case WordApplied applied:
                        WordFormed?.Invoke(applied.Word, 0);
                        if (!_skipRequested && !_cancelled)
                            _board.ShowWordPopup(applied.Word, applied.Path);
                        break;
                    case WordRejected rejected:
                        await PlayRejection(rejected);
                        break;
                    case SwapApplied swap:
                        await PlaySwap(swap.A, swap.B);
                        break;
                    case SwapReverted revert:
                        await PlaySwap(revert.A, revert.B); // a revert slides the same two tiles back
                        break;
                    case WaveStarted started:
                        _wave = started.Index;
                        WaveChanged?.Invoke(started.Index);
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
    /// Skip-tap: finishes the current move instantly. Running animations snap to their
    /// final values (<see cref="TileVisual.FastForward"/>), pending gaps are dropped and
    /// the remaining events apply with zero duration.
    /// </summary>
    public void RequestSkip()
    {
        if (!_isPlaying)
            return;

        _skipRequested = true;
        foreach (var view in _board.Tiles)
            view.FastForward();
        _board.ClearPopups(); // skip-tap: overlays die with the fast-forward, not later
        _skipSignal?.TrySetResult(true);
    }

    /// <summary>
    /// Aborts playback without finishing it (restart/shuffle re-render mid-animation):
    /// the play loop exits at its next cancellation check without touching the view again.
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

        return Anim(Task.WhenAll(
            viewA.MoveTo(b.Row, b.Col, Effective(Timings.Swap), Easing.CubicInOut),
            viewB.MoveTo(a.Row, a.Col, Effective(Timings.Swap), Easing.CubicInOut)));
    }

    /// <summary>
    /// Reports the wave's words and spawns each one's popup (<c>WORD +points</c>) at
    /// the word's centroid, then flashes all removed visuals amber, fades/shrinks them
    /// out in parallel and takes them off the view once they are gone.
    /// </summary>
    private async Task PlayRemoval(TilesRemoved removed)
    {
        foreach (var wordTiles in removed.Tiles.GroupBy(t => t.Word))
        {
            WordFormed?.Invoke(wordTiles.Key, _wave);
        }

        var views = removed.Tiles
            .Select(t => _board.TileById(t.TileId))
            .Where(v => v is not null)
            .Select(v => v!)
            .ToList();

        // The amber flash reads as "these tiles are the word" — then the fade takes them out.
        await Anim(Task.WhenAll(views.Select(v => v.Glow(Effective(140)))));
        await Anim(Task.WhenAll(views.Select(v => v.FadeOut(Effective(Timings.Remove)))));

        if (_cancelled)
            return; // a restart tore the view down mid-fade; nothing left to remove

        foreach (var view in views)
            _board.RemoveTile(view.TileId);
    }

    /// <summary>An invalid trail: the traced tiles pulse red; the board is untouched.</summary>
    private async Task PlayRejection(WordRejected rejected)
    {
        if (_skipRequested || _cancelled)
            return;

        await Anim(_board.ShowRejectionFlash(rejected.Path));
    }

    /// <summary>One fall: the surviving tile keeps its id, so its visual slides down to the new row.</summary>
    private Task PlayFall(FallMove move) =>
        _board.TileById(move.TileId) is { } view
            ? Anim(view.MoveTo(move.ToRow, move.Col, Effective(Timings.Fall), Easing.CubicOut))
            : Task.CompletedTask;

    /// <summary>
    /// Creates a visual per spawned tile (already positioned above the board) and drops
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
            drops.Add(Anim(view.DropIn(tile.Row, tile.Col, Effective(Timings.Spawn), dropHeight)));
        }

        return Task.WhenAll(drops);
    }

    /// <summary>
    /// The aging effect: one soft glow pulse while the letter goes through the
    /// shuffle flourish, both concurrently — the beat reads as "this tile just changed".
    /// </summary>
    private async Task PlayMutation(TileMutated mutated)
    {
        if (_board.TileById(mutated.TileId) is not { } view)
            return; // defensive: the engine log always references a live tile

        await Anim(Task.WhenAll(
            view.HintPulse(1, Effective(MutationMs)),
            view.SetLetterWithFlourish(mutated.NewLetter, Effective(MutationMs))));
    }

    /// <summary>
    /// Wraps an animation await so a skip-tap also unblocks it: the winner is whichever
    /// comes first, the animation's own completion or the skip signal. The skip path
    /// has already fast-forwarded the visuals, so abandoning the animation task is safe.
    /// </summary>
    private async Task Anim(Task animation)
    {
        var signal = _skipSignal;
        if (signal is null)
        {
            await animation;
            return;
        }

        await await Task.WhenAny(animation, signal.Task);
    }

    /// <summary>A duration that collapses to 0 once a skip was requested — remaining effects snap.</summary>
    private int Effective(int durationMs) => _skipRequested ? 0 : Math.Max(0, durationMs);

    /// <summary>Waits out a gap, but no longer than until the next skip: whichever comes first.</summary>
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
