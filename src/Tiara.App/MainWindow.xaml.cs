using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NLog;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// The game window: an application <see cref="System.Windows.Controls.Menu"/> (Game:
/// New Board / Shuffle / Hint / Settings / Exit; Help: How to Play / About), the
/// <see cref="BoardControl"/>, the list of words found so far, and a status bar
/// (score / combo / words count / moves on the left; the keyboard cheatsheet and the
/// "no moves" hint on the right). Every player swap and every shuffle
/// runs through <see cref="RunMove"/>, which holds the input lock while the move's
/// event log plays as an animation (<see cref="AnimationPlayer.PlayAsync"/>) — words
/// join the side list as their removal waves animate, the combo indicator ticks up
/// per wave, and score/combo settle when <see cref="MoveFinished"/> plays. All awaits
/// are on the UI thread.
/// </summary>
/// <remarks>
/// Since Step 11 the score counts up: <see cref="UpdateStatusBar"/> steps the score
/// text from its previous value to the new one over ~400 ms (an await loop — no
/// timers). A newer update supersedes a running count-up, and each run ends on its
/// exact target, so the value shown when <see cref="MoveFinished"/> settles is
/// always the engine's authoritative score.
/// </remarks>
/// <remarks>
/// Step 12 adds the Hint command (<see cref="ShowHint"/>, Game menu / H key) — pure
/// advice that pulses one valid swap's two tiles and never changes board or score —
/// and the move counter ("Moves"): only successful player swaps count, telling them
/// apart from a shuffle's always-successful log by the flag the swap call site
/// passes to <see cref="RunMove"/>; restart and settings-apply reset the count.
/// </remarks>
/// <remarks>
/// The window owns a replaceable <see cref="GameComposition"/> (engine + dictionary):
/// applying settings saves the config to <c>%AppData%/Tiara/config.json</c> via
/// <see cref="ConfigStore"/>, composes a fresh game and re-renders wholesale — always
/// starting a new round, without a confirmation prompt. A pinned
/// <see cref="GameConfig.Seed"/> also makes <see cref="RestartRound"/> recompose, so
/// every restart replays the seed's first board; an unseeded game just restarts its
/// engine. The title bar shows the current dictionary size; after every finished move
/// (and every round reset) <see cref="UpdateNoMovesHint"/> re-checks
/// <see cref="GameEngine.HasAnyValidSwap"/> and surfaces the Shuffle hint on a dead board.
/// </remarks>
/// <remarks>
/// Step 13 makes every recomposition async (<see cref="ComposeAndApplyAsync"/>): the
/// compose runs on a background thread behind a composing UI — the board input lock
/// (reused from move playback; the player is NOT cancelled, the old game stays on
/// screen and its in-flight animations may finish), the Game menu disabled (Settings
/// included — no second apply), a wait cursor and the "Composing new dictionary…"
/// status. The flag-guard makes re-entry (double clicks, R/S keys mid-compose) a
/// no-op, so exactly one composition ever applies. No <c>ConfigureAwait(false)</c>:
/// everything after each await runs on the UI thread.
/// </remarks>
/// <remarks>
/// Step 14 gives the round stakes and a memory. The all-time best lives in
/// <c>%AppData%/Tiara/highscore.json</c> (<see cref="ScoreStore"/>): every finished move
/// — shuffle cascades included — whose score exceeds it writes the new entry
/// through (at most one write per finished move, since only record-breaking moves
/// write), updates the status bar's <c>Best: N</c> and earns the one-time
/// "NEW BEST!" banner; Game → Reset High Score clears the file after a confirm.
/// The words panel carries this round's summary (words, moves, best combo, longest
/// word — pure event data, zeroed by <see cref="ResetRoundUi"/> while Best
/// survives), and when <see cref="UpdateNoMovesHint"/> finds a dead board it shows
/// the round-over banner ("No moves left — round over.") with those same numbers,
/// once per dead episode — dismissed by the next restart/shuffle, which re-renders
/// the board and sweeps the banners.
/// </remarks>
/// <remarks>
/// Step 15 makes the window's size a non-event. The words list's
/// <see cref="System.Windows.Controls.ScrollViewer"/> has a fixed height tied to
/// the board's pixel height (<see cref="UpdateWordsPanelHeight"/>, recalculated on
/// every composition), so it scrolls internally and the window never grows as
/// words accumulate; the window itself starts <c>SizeToContent</c> (centered) but
/// freezes at its content size on first render (<see cref="OnContentRendered"/>),
/// re-fitting only when a composition changes the board
/// (<see cref="RefitWindowToContent"/>, clamped to the primary screen's work area
/// so a huge board cannot overflow). Where the window was when it closed persists
/// through <see cref="UiStateStore"/> and is restored — clamped — on the next
/// start. The words list itself is per-move ("last combo"): every move and shuffle
/// starts from an empty list (<see cref="RunMove"/>), while the round totals live
/// in the stats row and the status bar (<see cref="_roundWordCount"/>).
/// </remarks>
/// <remarks>
/// Step 16 adds a few meaningful log entries (NLog, see <c>nlog.config</c>):
/// compose/settings failures log their exception on the <see cref="ShowGameError"/>
/// path before the unchanged dialog appears, round restarts and dead-board hints
/// log at Debug, and <see cref="OnClosing"/> records the final score and best at
/// Info. Nothing per-tile/per-move is logged at Info.
/// </remarks>
public partial class MainWindow : Window
{
    /// <summary>Total duration of the score count-up, in ms.</summary>
    private const int ScoreCountUpMs = 400;

    /// <summary>One step of the score count-up, in ms — ~10 interpolated values shown.</summary>
    private const int ScoreStepMs = 40;

    /// <summary>How long the dead-board hint stays red after a Hint on a dead board, in ms.</summary>
    private const int NoMovesFlashMs = 600;

    /// <summary>The alert red of the dead-board hint flash.</summary>
    private static readonly Brush AlertBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xF8, 0x51, 0x49)));

    /// <summary>The window's logger (Step 16) — few, meaningful entries only.</summary>
    private static readonly Logger Log = LogManager.GetCurrentClassLogger();

    private TrailGameComposition _game;
    private readonly ObservableCollection<WordEntry> _words = new();
    private bool _isProcessingMove;

    /// <summary>
    /// True while a settings/restart composition runs on a background thread
    /// (Step 13). Set synchronously before the first await — that is the
    /// re-entry guard against double applies — and checked by
    /// <see cref="RunMove"/> and the round commands so nothing races the
    /// wholesale game swap of <see cref="ApplyComposition"/>.
    /// </summary>
    private bool _isComposing;

    /// <summary>
    /// True while the move being played originated from a player swap — only then may
    /// a successful <see cref="MoveFinished"/> increment the move counter (a shuffle's
    /// auto-clear log is always successful but never a player move).
    /// </summary>
    private bool _swapCountsAsMove;

    /// <summary>Successful player swaps this round; shown as "Moves: N", reset by <see cref="ResetRoundUi"/>.</summary>
    private int _moveCount;

    /// <summary>
    /// The all-time best entry (Step 14), loaded once at construction and written
    /// through by <see cref="UpdateHighScore"/> whenever a finished move's score
    /// exceeds it. Round resets never touch it — Best is global, not per-round.
    /// </summary>
    private HighScoreEntry _best;

    /// <summary>This round's best combo multiplier (×N; 0 = no combo formed yet) — the stats panel's "Best combo" and a candidate for the stored entry.</summary>
    private int _roundBestCombo;

    /// <summary>This round's longest word so far (lower-case as formed; empty while none) — the stats panel's "Longest" and a candidate for the stored entry.</summary>
    private string _roundLongestWord = string.Empty;

    /// <summary>
    /// True once the current round's dead-board banner has been shown — it is a
    /// moment, not a state, so re-checks on a dead board (hint flash, failed swaps)
    /// never stack copies. A live board or a round reset re-arms it.
    /// </summary>
    private bool _roundOverShown;

    /// <summary>
    /// This round's word total (Step 15): every word of every move and shuffle
    /// accumulates here — unlike <see cref="_words"/>, which only ever holds the
    /// most recent move's entries. Feeds the status bar's Words count and the
    /// stats row; reset by <see cref="ResetRoundUi"/>.
    /// </summary>
    private int _roundWordCount;

    /// <summary>
    /// True once the window's bounds are explicit and <see cref="Window.SizeToContent"/>
    /// is off — either frozen from the first content-driven layout
    /// (<see cref="OnContentRendered"/>), re-fitted after a board-size change
    /// (<see cref="RefitWindowToContent"/>) or restored from
    /// <see cref="UiStateStore"/> before the first show (<see cref="RestoreUiState"/>).
    /// While false the window still follows its content.
    /// </summary>
    private bool _boundsFrozen;

    /// <summary>True once the window's HWND exists (<see cref="OnSourceInitialized"/>).</summary>
    private bool _windowShown;

    /// <summary>The last score value written to the bar (the count-up's starting point).</summary>
    private int _shownScore;

    /// <summary>Generation of the running count-up; bumping it retires the previous run.</summary>
    private int _scoreRun;

    /// <summary>Generation of the running dead-board hint flash; bumping it retires the previous run.</summary>
    private int _noMovesFlashRun;

    /// <summary>The no-moves hint's resting brush (captured from XAML) — where the red flash returns to.</summary>
    private readonly Brush _noMovesRestingBrush;

    private WordTrailEngine Engine => _game.Engine;

    /// <summary>The window takes its fully composed trail game (built by <see cref="GameSetup"/> in App).</summary>
    public MainWindow(TrailGameComposition game)
    {
        InitializeComponent();
        _game = game ?? throw new ArgumentNullException(nameof(game));
        _noMovesRestingBrush = NoMovesHint.Foreground;

        WordsList.ItemsSource = _words;
        Board.TrailSubmitted += OnTrailSubmitted;
        Board.Player.WordFormed += OnWordFormed;
        Board.Player.WaveChanged += OnWaveChanged;
        Board.Player.MoveCompleted += OnMoveCompleted;
        _best = ScoreStore.Load();
        BestText.Text = _best.HighScore.ToString();
        ApplyComposition(_game);
        RestoreUiState();
    }

    /// <summary>
    /// The HWND exists: cap the window at the primary screen's work area. This is
    /// the clamp for content-driven sizing (a huge board, e.g. 20×20, would
    /// otherwise overflow the screen through <see cref="Window.SizeToContent"/>);
    /// <see cref="FreezeWindowBounds"/> enforces it numerically as well when the
    /// bounds become explicit.
    /// </summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _windowShown = true;
        var work = SystemParameters.WorkArea;
        MaxWidth = work.Width;
        MaxHeight = work.Height;
    }

    /// <summary>
    /// First layout is done (Step 15): the window has its content-driven size —
    /// freeze it. From here on <see cref="Window.SizeToContent"/> is off and the
    /// bounds are explicit, so nothing that merely changes content (words
    /// streaming into the fixed-height list, status-bar texts) can move the window;
    /// only a board-size change re-fits it (<see cref="RefitWindowToContent"/>).
    /// A window restored from persisted bounds skips this — its bounds were
    /// explicit before the show already.
    /// </summary>
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_boundsFrozen)
            return;

        FreezeWindowBounds();
        _boundsFrozen = true;
    }

    /// <summary>
    /// Persists the window placement on the way out (Step 15):
    /// <see cref="Window.RestoreBounds"/> reports the normal-state rectangle, so a
    /// window closed while minimized still saves where the player left it.
    /// Step 16 logs the session's end — final score and all-time best at Info.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        Log.Info("closing: score {0}, best {1}", Engine.Score, _best.HighScore);
        var bounds = RestoreBounds;
        if (bounds.Width > 0 && bounds.Height > 0)
            UiStateStore.Save(new UiState(bounds.Left, bounds.Top, bounds.Width, bounds.Height));
    }

    /// <summary>
    /// Restores the persisted placement (<see cref="UiStateStore.Load"/>) before the
    /// first show, clamped into the primary screen's work area so a monitor change
    /// since the last run cannot strand the window. Missing/corrupt state — or a
    /// first run — leaves the XAML defaults in charge: size to content, centered.
    /// </summary>
    private void RestoreUiState()
    {
        if (UiStateStore.Load() is not { } state)
            return;

        var bounds = UiStateStore.ClampToScreen(state, SystemParameters.WorkArea);
        _boundsFrozen = true; // bounds are explicit — OnContentRendered must not override them
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = bounds.WindowLeft;
        Top = bounds.WindowTop;
        Width = bounds.WindowWidth;
        Height = bounds.WindowHeight;
    }

    /// <summary>
    /// Turns off content-driven sizing and pins the window at its current size,
    /// numerically clamped to the primary screen's work area (belt and braces on
    /// top of the <see cref="Window.MaxWidth"/>/<see cref="Window.MaxHeight"/> cap).
    /// </summary>
    private void FreezeWindowBounds()
    {
        SizeToContent = SizeToContent.Manual;
        var work = SystemParameters.WorkArea;
        Width = Math.Min(ActualWidth, work.Width);
        Height = Math.Min(ActualHeight, work.Height);
    }

    /// <summary>
    /// Re-fits the frozen window to its (new) content — the board-size-change path
    /// (Step 15). Sizing to content once more measures the new board plus the
    /// recalculated words panel, then <see cref="FreezeWindowBounds"/> pins the
    /// result, clamped to the work area. The HWND resize happens synchronously in
    /// the layout triggered by switching <see cref="Window.SizeToContent"/> on.
    /// Before the first show this is a no-op: the first layout sizes to content
    /// (or the restored bounds) anyway.
    /// </summary>
    private void RefitWindowToContent()
    {
        if (!_windowShown)
            return;

        ClearValue(WidthProperty);
        ClearValue(HeightProperty);
        SizeToContent = SizeToContent.WidthAndHeight;
        UpdateLayout();
        FreezeWindowBounds();
        _boundsFrozen = true;
    }

    private void OnTrailSubmitted(object? sender, TrailSubmittedEventArgs e) =>
        SubmitTrail(e.Path);

    /// <summary>
    /// Plays one submitted trail through the real move pipeline — the board's
    /// <see cref="BoardControl.TrailSubmitted"/> entry point routes here, and a
    /// harness can call it directly with a path instead of synthesizing pointer
    /// input (same <see cref="RunMove"/> call either way).
    /// </summary>
    public void SubmitTrail(IReadOnlyList<TilePos> path) =>
        RunMove(
            () => Engine.TryWord(path.Select(p => (p.Row, p.Col)).ToList()),
            countsAsPlayerSwap: true);

    private void OnRestartClick(object sender, RoutedEventArgs e) => RestartRound();

    private void OnShuffleClick(object sender, RoutedEventArgs e) => ShuffleBoard();

    private void OnHintClick(object sender, RoutedEventArgs e) => ShowHint();

    /// <summary>
    /// Game → Reset High Score (Step 14): a confirm MessageBox, then
    /// <see cref="ResetHighScore"/>. The confirm is the only human-gated part; the
    /// harness drives the core method directly.
    /// </summary>
    private void OnResetHighScoreClick(object sender, RoutedEventArgs e)
    {
        var detail = _best.HighScore > 0
            ? $"The recorded best is {_best.HighScore}."
            : "No high score is recorded yet.";
        var confirmed = MessageBox.Show(
            $"{detail}\n\nReset the high score?",
            "TIARA — reset high score", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (confirmed != MessageBoxResult.OK)
            return;

        ResetHighScore();
    }

    /// <summary>
    /// Clears the stored bests (<see cref="ScoreStore.Reset"/>) and the status bar's
    /// Best with them; the running round is untouched (public so the headless
    /// harness drives the reset without the confirmation MessageBox).
    /// </summary>
    public void ResetHighScore()
    {
        ScoreStore.Reset();
        _best = HighScoreEntry.Empty;
        BestText.Text = "0";
    }

    private async void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_isComposing)
            return; // an apply is already composing — the menu is disabled, belt and braces

        var dialog = new SettingsWindow(Engine.Config) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is not { } config)
            return; // cancelled → discard

        await ApplySettingsAsync(config);
    }

    /// <summary>
    /// The settings-apply path once a validated config exists (public so the
    /// Step 13 headless harness drives the real async path; the menu handler is
    /// just dialog + this). Re-entrant calls while a composition is in flight
    /// return immediately — the double-apply guard.
    /// </summary>
    public Task ApplySettingsAsync(GameConfig config) =>
        ComposeAndApplyAsync(config, "applying settings", persist: true);

    /// <summary>
    /// Compose-then-apply, shared by settings and seeded restart (Step 13). The
    /// composition runs on a background thread (<see cref="GameSetup.Compose"/>
    /// is pure BCL, no UI affinity) behind the composing UI — see
    /// <see cref="BeginComposeUi"/>. The old game is NOT torn down while the new
    /// one builds: the player is not cancelled (a running animation finishes
    /// under the lock) and the old engine stays untouched until the swap, so
    /// the board behind the wait cursor is always a consistent, live game.
    /// Back on the UI thread the ordering is exactly the synchronous-era one —
    /// compose, then persist, then <see cref="ApplyComposition"/> — so a broken
    /// word-list path never destroys the running game. Expected failures
    /// (<see cref="ConfigException"/>, <see cref="IOException"/>) restore the
    /// UI first and then show <see cref="ShowGameError"/>; anything unexpected
    /// escapes to the dispatcher (never swallowed).
    /// </summary>
    private async Task ComposeAndApplyAsync(GameConfig config, string errorAction, bool persist)
    {
        if (_isComposing)
            return;

        _isComposing = true;
        BeginComposeUi();
        try
        {
            var composed = await Task.Run(() => GameSetup.ComposeTrail(config)); // resumes on the UI thread
            if (persist)
                ConfigStore.Save(config, AppConfigLoader.UserConfigPath);
            ApplyComposition(composed); // always a fresh round — no confirmation (prototype)
        }
        catch (Exception ex) when (ex is ConfigException or IOException)
        {
            EndComposeUi(); // restore the old game's controls before the modal covers them
            ShowGameError(ex, errorAction);
            return;
        }
        finally
        {
            EndComposeUi(); // idempotent: a no-op when the error path already restored
        }

        // Re-fit only now, with the composing status hidden: a re-fit triggered while
        // "Composing new dictionary…" is up would measure that transient text into
        // the window's width and freeze the slack. (The error path returns above —
        // a failed compose keeps the old game and its old, still-fitting size.)
        RefitWindowToContent();
    }

    /// <summary>The composing state (Step 13): board locked, Game menu — Settings
    /// included — disabled, "Composing new dictionary…" status up, wait cursor.</summary>
    private void BeginComposeUi()
    {
        Board.IsInputLocked = true;
        GameMenu.IsEnabled = false;
        ComposingStatus.Visibility = Visibility.Visible;
        Cursor = Cursors.Wait;
    }

    /// <summary>Ends the composing state. Idempotent, so the error path can
    /// restore the UI before its MessageBox and the finally clause follows as a
    /// harmless no-op. Clearing the input lock here also covers the move that
    /// was still animating when composing began (its own finally defers to this).</summary>
    private void EndComposeUi()
    {
        if (!_isComposing)
            return;

        _isComposing = false;
        Board.IsInputLocked = false;
        GameMenu.IsEnabled = true;
        ComposingStatus.Visibility = Visibility.Collapsed;
        Cursor = null; // null restores the default cursor
    }

    private void OnHowToPlayClick(object sender, RoutedEventArgs e) =>
        new HowToPlayWindow(Engine.Config.MinWordLength) { Owner = this }.ShowDialog();

    private void OnAboutClick(object sender, RoutedEventArgs e) =>
        new AboutWindow(_game.WordCount, DictionaryPathInUse()) { Owner = this }.ShowDialog();

    /// <summary>Cancels any in-flight playback (so pending animation tasks resolve
    /// during teardown) and closes the window, which ends the application.</summary>
    private void OnExitClick(object sender, RoutedEventArgs e)
    {
        Board.Player.Cancel();
        Close();
    }

    /// <summary>
    /// The resolved word-list path the current dictionary was loaded from — what the
    /// About dialog shows. The configured (possibly relative) path is the fallback
    /// when the file has vanished since composition; nothing here can throw.
    /// </summary>
    private string DictionaryPathInUse()
    {
        try
        {
            return AppConfigLoader.ResolveWordListPath(Engine.Config);
        }
        catch (ConfigException)
        {
            return Engine.Config.WordListPath;
        }
    }

    /// <summary>
    /// Keyboard shortcuts (documented in the status bar): plain R restarts, plain S
    /// shuffles, plain H hints — the same code paths as the menu items (which show
    /// the gestures as <c>InputGestureText</c>). Any modifier combination
    /// is left alone so future bindings stay free.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None)
            return;

        if (e.Key == Key.R)
        {
            RestartRound();
            e.Handled = true;
        }
        else if (e.Key == Key.S)
        {
            ShuffleBoard();
            e.Handled = true;
        }
        else if (e.Key == Key.H)
        {
            ShowHint();
            e.Handled = true;
        }
    }

    private async void RestartRound() => await RestartRoundCoreAsync();

    /// <summary>
    /// The awaitable restart (public so the headless harness drives the real
    /// seeded-recompose path; the async-void wrapper is what the R key and the menu
    /// use, keeping unexpected exceptions on the dispatcher as before).
    /// </summary>
    public Task RestartRoundAsync() => RestartRoundCoreAsync();

    private async Task RestartRoundCoreAsync()
    {
        if (_isComposing)
            return; // a composition is already swapping the game wholesale

        Log.Debug("restart: {0}", Engine.Config.Seed is null
            ? "fresh round from the running engine"
            : "recomposing the seed's first board");

        if (Engine.Config.Seed is null)
        {
            // Abort any in-flight playback first: the loop exits without touching the
            // canvas again, and the fresh render below becomes the only visual truth.
            Board.Player.Cancel();
            Engine.Restart();
            ResetRoundUi();
            return;
        }

        // A pinned seed replays the seed's first board on every restart, so recompose
        // (the dictionary is usually cached — this costs one board generation) — off
        // the UI thread through the same guarded async path as settings-apply since
        // Step 13, but persisting nothing (the config was already persisted when it
        // was applied). If the word list vanished since startup, the current game
        // keeps running.
        await ComposeAndApplyAsync(Engine.Config, "restart", persist: false);
    }

    /// <summary>
    /// The shuffle command (menu / S key). Public so the headless harness drives the
    /// real path; completion is observed via <see cref="IsProcessingMove"/>.
    /// </summary>
    public void ShuffleBoard() =>
        RunMove(() =>
        {
            // Shuffle keeps tile ids/positions but re-deal the letters in place, and its
            // event log (the auto-clear cascade) says nothing about them — so the views
            // adopt the new letters before the cascade plays.
            var events = Engine.Shuffle();
            Board.SyncTileLetters(Engine.Board);
            return events;
        });

    /// <summary>
    /// The Hint command (Game menu / H), trail edition: pure advice. On a live board
    /// the engine's solver (<see cref="WordTrailEngine.FindAnyWord"/>) returns a
    /// traceable word and its path pulses on the board — board, score and move
    /// counter never change; on a dead board the status bar's no-words hint flashes
    /// red (<see cref="FlashNoMovesHintAsync"/>). Ignored while a move is playing
    /// (the input lock), so a hint can never interleave with move animations.
    /// </summary>
    public void ShowHint()
    {
        if (_isProcessingMove || Board.IsInputLocked)
            return;

        if (Engine.FindAnyWord() is not { } word)
        {
            Log.Debug("hint requested on a dead board");
            _ = FlashNoMovesHintAsync();
            return;
        }

        _ = Board.ShowHintPathPulse(word.Path);
    }

    /// <summary>
    /// The dead-board answer to Hint: the no-moves text turns alert red for
    /// <see cref="NoMovesFlashMs"/> ms, then returns to its resting amber and the
    /// engine-derived visibility. Generation-guarded like the score count-up: a
    /// newer flash supersedes a running one, and only the latest run restores the
    /// resting look.
    /// </summary>
    private async Task FlashNoMovesHintAsync()
    {
        var run = ++_noMovesFlashRun;
        NoMovesHint.Visibility = Visibility.Visible; // a dead board shows it anyway — belt and braces
        NoMovesHint.Foreground = AlertBrush;
        await Task.Delay(NoMovesFlashMs);
        if (run != _noMovesFlashRun)
            return;

        NoMovesHint.Foreground = _noMovesRestingBrush;
        UpdateNoMovesHint();
    }

    /// <summary>
    /// Swaps in a newly composed game: abort any in-flight playback, adopt the engine
    /// (timings included), re-render the board wholesale (sizes may differ), resize
    /// the words panel to the new board's pixel height (Step 15), reset the round UI
    /// and re-title the window to the new dictionary size. The window itself is
    /// re-fitted by the caller once the composing chrome is gone.
    /// </summary>
    private void ApplyComposition(TrailGameComposition game)
    {
        Board.Player.Cancel();
        _game = game;
        Board.Player.Timings = Engine.Config.AnimationMs;
        Board.DiagonalStepsAllowed = Engine.Config.AllowDiagonals;
        SyncSmartDropControls();
        ResetRoundUi();
        UpdateWordsPanelHeight();
        Title = $"TIARA — {game.WordCount:N0} words";
        AppliedCompositions++;
    }

    /// <summary>
    /// Step 26: the luck slider writes the engine's live
    /// <see cref="WordTrailEngine.Luck"/> between moves — the falling letters' bias
    /// changes mid-game, no restart needed. The value text tracks the thumb.
    /// </summary>
    private void OnLuckChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_game is null)
            return; // the XAML's initial Value fires before the first composition lands

        var luck = Math.Clamp(e.NewValue, 0, 1);
        Engine.Luck = luck;
        LuckValueText.Text = luck.ToString("0.00");
    }

    /// <summary>
    /// Step 26: the bottom-row boost toggle switches the engine's live
    /// <see cref="WordTrailEngine.MutationMode"/> between the smart reroll and none —
    /// independent of luck, so players who want drop-only bias can turn it off.
    /// </summary>
    private void OnSmartRerollToggled(object sender, RoutedEventArgs e)
    {
        if (_game is null)
            return;

        Engine.MutationMode = SmartRerollCheckBox.IsChecked == true
            ? MutationMode.SmartBottomRow
            : MutationMode.None;
    }

    /// <summary>Points the smart-drop controls at the freshly composed engine (the saved config carries both values).</summary>
    private void SyncSmartDropControls()
    {
        LuckSlider.Value = Engine.Luck;
        SmartRerollCheckBox.IsChecked = Engine.MutationMode == MutationMode.SmartBottomRow;
    }

    /// <summary>
    /// Ties the words list's viewport height to the board's pixel height
    /// (boardSize × <see cref="TileView.CellSize"/>, Step 15): with the height
    /// fixed, the <see cref="System.Windows.Controls.ScrollViewer"/> scrolls
    /// internally and the window's size becomes stable per board size instead of
    /// growing as words accumulate. Recalculated on every composition — the only
    /// thing that changes the board's dimensions.
    /// </summary>
    private void UpdateWordsPanelHeight() =>
        WordsScroll.Height = Engine.Config.BoardSize * TileView.CellSize;

    /// <summary>True while an off-thread composition is in flight (read-only
    /// diagnostic; the Step 13 harness asserts it mid-compose).</summary>
    public bool IsComposing => _isComposing;

    /// <summary>The board input-lock state (read-only diagnostic; the Step 13
    /// harness asserts input is locked while composing and re-enabled after).</summary>
    public bool IsBoardInputLocked => Board.IsInputLocked;

    /// <summary>Whether the Game menu is enabled (read-only diagnostic; the
    /// Step 13 harness asserts it is disabled while composing).</summary>
    public bool IsGameMenuEnabled => GameMenu.IsEnabled;

    /// <summary>Compositions applied so far, the constructor's initial one
    /// included (read-only diagnostic; the Step 13 harness's double-apply
    /// guard assertion counts these).</summary>
    public int AppliedCompositions { get; private set; }

    /// <summary>True while a move's playback runs (read-only diagnostic; the
    /// Step 14 harness awaits a move's completion on it).</summary>
    public bool IsProcessingMove => _isProcessingMove;

    /// <summary>The all-time best entry as the window holds it (read-only
    /// diagnostic; the Step 14 harness asserts it after record moves and the reset).</summary>
    public HighScoreEntry Best => _best;

    /// <summary>The status bar's Best text (read-only diagnostic; the Step 14
    /// harness asserts it tracks the stored entry).</summary>
    public string BestStatusText => BestText.Text;

    /// <summary>The status bar's Score text (read-only diagnostic; settles on the
    /// engine score once the count-up finishes).</summary>
    public string ScoreStatusText => ScoreText.Text;

    /// <summary>The words panel's stats-row text (read-only diagnostic; the Step 14
    /// harness asserts accumulation across the session and the reset).</summary>
    public string RoundStatsText => RoundStatsBlock.Text;

    /// <summary>This round's best combo multiplier, 0 before the first combo (read-only diagnostic).</summary>
    public int RoundBestCombo => _roundBestCombo;

    /// <summary>This round's longest word, empty before the first word (read-only diagnostic).</summary>
    public string RoundLongestWord => _roundLongestWord;

    /// <summary>Words found this round, shuffle auto-clears included (read-only
    /// diagnostic). Since Step 15 this is a running total, while the visible list
    /// only holds the most recent move's entries — see <see cref="LastComboWordCount"/>.</summary>
    public int WordsFound => _roundWordCount;

    /// <summary>Entries currently in the words list — by Step 15 semantics exactly
    /// the most recent move's/shuffle's word count (0 before the first move, and
    /// after a failed swap or round reset) (read-only diagnostic).</summary>
    public int LastComboWordCount => _words.Count;

    /// <summary>The words list viewport's fixed height in px — boardSize ×
    /// <see cref="TileView.CellSize"/> (read-only diagnostic; the Step 15 harness
    /// asserts it tracks board-size changes).</summary>
    public double WordsPanelHeight => WordsScroll.Height;

    /// <summary>True once the window's bounds are explicit and stable — restored,
    /// frozen from the first layout, or re-fitted after a board-size change
    /// (read-only diagnostic; the Step 15 harness waits for the first freeze).</summary>
    public bool IsBoundsFrozen => _boundsFrozen;

    /// <summary>The config currently in play — what the Settings dialog pre-fills
    /// from and what a restart recomposes with (read-only diagnostic).</summary>
    public GameConfig EffectiveConfig => Engine.Config;

    /// <summary>
    /// The solver's hint word for the live board, or null on a dead board (read-only
    /// diagnostic; harnesses drive real moves through <see cref="SubmitTrail"/>
    /// without duplicating the search).
    /// </summary>
    public WordTrailEngine.TrailWord? FindHintWord() => Engine.FindAnyWord();

    /// <summary>Successful player swaps this round (read-only diagnostic).</summary>
    public int MoveCount => _moveCount;

    /// <summary>Texts of the live banners — the new-best and round-over overlays
    /// (read-only diagnostic; the Step 14 harness counts them per move).</summary>
    public IReadOnlyList<string> BannerTexts => Board.Banners.Select(b => b.Text).ToList();

    /// <summary>The live banner overlays themselves (read-only diagnostic; the
    /// harness checks instance identity across restarts — a cleared-then-reshown
    /// banner is a fresh instance).</summary>
    public IReadOnlyList<PopupLabel> LiveBanners => Board.Banners;

    /// <summary>
    /// Round reset shared by restart and settings-apply: fresh visuals, zeroed
    /// per-round stats — the words list (which since Step 15 only ever holds the
    /// last combo anyway), the move counter, the round word total and the Step 14
    /// round summary (best combo / longest word / dead-board banner latch) all
    /// start over. The status bar's Best is deliberately untouched: the all-time
    /// record survives rounds and sessions alike.
    /// </summary>
    private void ResetRoundUi()
    {
        _words.Clear();
        _roundWordCount = 0;
        WordsText.Text = "0";
        _moveCount = 0;
        MovesText.Text = "0";
        _roundBestCombo = 0;
        _roundLongestWord = string.Empty;
        _roundOverShown = false;
        UpdateRoundStats();
        Board.RenderBoard(Engine.Board); // sweeps the banners with the old round's popups
        UpdateStatusBar(Engine.Score, comboDepth: 0);
        UpdateNoMovesHint();
    }

    /// <summary>
    /// Runs one engine call and plays its event log as an animation, holding the
    /// input lock for the whole playback. Re-entry (rapid clicks, Shuffle during a
    /// move) returns immediately; the board routes clicks while locked to the
    /// player's skip, which finishes the move instantly. Only the player-swap call
    /// site passes <paramref name="countsAsPlayerSwap"/> — that flag is what lets
    /// <see cref="OnMoveCompleted"/> tell a real move apart from a shuffle's
    /// always-successful auto-clear log.
    /// </summary>
    /// <remarks>
    /// Step 15: the words list is "last combo" — it is emptied at the start of every
    /// move and shuffle (failed swaps included: their words are, precisely, none),
    /// so it always shows exactly the most recent move's words/waves. The round
    /// totals live in <see cref="_roundWordCount"/> and are untouched by the clear.
    /// </remarks>
    private async void RunMove(Func<IReadOnlyList<IEngineEvent>> play, bool countsAsPlayerSwap = false)
    {
        if (_isProcessingMove || _isComposing)
            return;

        _isProcessingMove = true;
        _swapCountsAsMove = countsAsPlayerSwap;
        _words.Clear(); // last-combo semantics: the new move's words replace the old
        Board.IsInputLocked = true;
        try
        {
            await Board.Player.PlayAsync(play());
        }
        finally
        {
            _isProcessingMove = false;
            _swapCountsAsMove = false;
            if (!_isComposing)
                Board.IsInputLocked = false; // while composing, EndComposeUi owns the lock
        }
    }

    private void OnWordFormed(string word, int wave)
    {
        _words.Add(new WordEntry(word, wave));
        _roundWordCount++;
        WordsText.Text = _roundWordCount.ToString();
        if (word.Length > _roundLongestWord.Length)
            _roundLongestWord = word;
        UpdateRoundStats();
    }

    private void OnWaveChanged(int wave)
    {
        // Wave 0 is the move's first match — no combo yet; wave 1+ deserves the "×N" flash.
        if (wave > 0)
            ComboText.Text = $"×{wave + 1}";
    }

    private void OnMoveCompleted(MoveResult result)
    {
        // Only a successful player swap is a "move" — a shuffle's log is always
        // successful but is not the player's doing, and a failed swap never counts.
        if (result.Success && _swapCountsAsMove)
        {
            _moveCount++;
            MovesText.Text = _moveCount.ToString();
        }

        // ComboDepth counts waves beyond the first, so a depth of 1 means two waves → ×2.
        if (result.ComboDepth > 0)
            _roundBestCombo = Math.Max(_roundBestCombo, result.ComboDepth + 1);
        UpdateRoundStats();
        UpdateStatusBar(result.Score, result.ComboDepth);
        UpdateHighScore(result.Score);
        // The engine board is final by now (stateless per move), so this is the cheap,
        // safe moment to detect a dead board.
        UpdateNoMovesHint();
    }

    /// <summary>
    /// Shows or hides the status bar's "no words left" hint per
    /// <see cref="WordTrailEngine.HasAnyWord"/>, and gives a dead board its moment:
    /// the round-over banner with the closing summary, once per dead episode (see
    /// <see cref="_roundOverShown"/>). Fired after every finished move and every
    /// round reset — including a board born dead (generation retry exhausted), whose
    /// banner reports an empty round. A live board re-arms the latch, and any
    /// wholesale re-render (<see cref="ResetRoundUi"/> →
    /// <see cref="BoardControl.RenderBoard"/>) sweeps the banner — the "dismissed by
    /// restart/shuffle" contract.
    /// </summary>
    private void UpdateNoMovesHint()
    {
        if (Engine.HasAnyWord())
        {
            NoMovesHint.Visibility = Visibility.Collapsed;
            _roundOverShown = false; // a live board may die again later — that earns a new banner
            return;
        }

        NoMovesHint.Visibility = Visibility.Visible;
        if (_roundOverShown)
            return;

        _roundOverShown = true;
        Log.Debug("no words left — round over at score {0} ({1} words)", Engine.Score, _roundWordCount);
        Board.ShowRoundOverBanner("No words left — round over.", RoundSummary());
    }

    /// <summary>
    /// Refreshes the words panel's stats row from the per-round fields — words and
    /// moves as plain counts (the round total, not the per-move list length), the
    /// combo as ×N (— before the first combo) and the longest word upper-cased with
    /// its length (— before the first word).
    /// </summary>
    private void UpdateRoundStats()
    {
        var combo = _roundBestCombo > 0 ? $"×{_roundBestCombo}" : "—";
        var longest = _roundLongestWord.Length > 0
            ? $"{_roundLongestWord.ToUpperInvariant()} ({_roundLongestWord.Length})"
            : "—";
        RoundStatsBlock.Text = $"Words {_roundWordCount} · Moves {_moveCount}\nBest combo {combo}\nLongest {longest}";
    }

    /// <summary>
    /// The dead-board banner's closing line: the round's score and its two headline
    /// records, mirroring the stats row's formatting.
    /// </summary>
    private string RoundSummary()
    {
        var combo = _roundBestCombo > 0 ? $"×{_roundBestCombo}" : "—";
        var longest = _roundLongestWord.Length > 0 ? _roundLongestWord.ToUpperInvariant() : "—";
        return $"Score {Engine.Score} · best combo {combo} · longest {longest}";
    }

    /// <summary>
    /// Step 14's write-through: a finished move whose score exceeds the stored best
    /// becomes the new entry — the score outright, the combo/longest-word bests as
    /// the merged maxima of what was stored and what this round showed — persisted
    /// (<see cref="ScoreStore.Save"/>, exactly one write per record-breaking move:
    /// non-records never write), reflected in the status bar's Best, and celebrated
    /// with the one-time golden "NEW BEST!" banner. Called for swap and shuffle
    /// finishes alike; a failed swap's unchanged score can never be a record.
    /// </summary>
    private void UpdateHighScore(int score)
    {
        if (score <= _best.HighScore)
            return;

        _best = new HighScoreEntry(
            score,
            Math.Max(_best.BestCombo, _roundBestCombo),
            _roundLongestWord.Length > _best.LongestWord.Length ? _roundLongestWord : _best.LongestWord);
        ScoreStore.Save(_best);
        BestText.Text = _best.HighScore.ToString();
        Board.ShowNewBestBanner();
    }

    /// <summary>
    /// Refreshes the combo indicator (×N for multi-wave moves, "—" otherwise) and
    /// starts the score count-up towards <paramref name="score"/>.
    /// </summary>
    private void UpdateStatusBar(int score, int comboDepth)
    {
        // ComboDepth counts waves beyond the first, so 1 means two waves → ×2.
        ComboText.Text = comboDepth > 0 ? $"×{comboDepth + 1}" : "—";
        StartScoreCountUp(score);
    }

    /// <summary>
    /// Kicks off (or supersedes) the count-up: the newest call owns the score text —
    /// the run it displaces stops writing at its next step and simply dies.
    /// </summary>
    private void StartScoreCountUp(int target) =>
        _ = CountUpScoreAsync(++_scoreRun, _shownScore, target);

    /// <summary>
    /// Steps the score text from <paramref name="from"/> to <paramref name="to"/> over
    /// ~<see cref="ScoreCountUpMs"/> ms on the UI thread — a plain await loop, so no
    /// timer exists to clean up (an abandoned run's pending delay elapses and dies,
    /// exactly like the animation player's gaps). The newest run always ends on its
    /// exact target: the engine score from <see cref="MoveFinished"/> is authoritative.
    /// </summary>
    private async Task CountUpScoreAsync(int run, int from, int to)
    {
        if (from == to)
        {
            _shownScore = to;
            ScoreText.Text = to.ToString();
            return;
        }

        var steps = Math.Max(1, ScoreCountUpMs / ScoreStepMs);
        for (var step = 1; step <= steps; step++)
        {
            await Task.Delay(ScoreStepMs);
            if (run != _scoreRun)
                return; // superseded by a newer update — it owns the text now

            _shownScore = (int)Math.Round(from + (to - (double)from) * step / steps);
            ScoreText.Text = _shownScore.ToString();
        }

        if (run != _scoreRun)
            return;

        _shownScore = to;
        ScoreText.Text = to.ToString();
    }

    /// <summary>Surfaces a compose/persist failure without crashing; the running game is
    /// untouched. Step 16 logs the exception before the dialog — the dialog itself is
    /// unchanged.</summary>
    private static void ShowGameError(Exception ex, string action)
    {
        Log.Error(ex, "compose failed while {0} — the running game is untouched", action);
        MessageBox.Show(
            $"{ex.Message}\n\nThe current game keeps running; {action} was cancelled.",
            "TIARA — configuration error", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}

/// <summary>One row of the words-found list: the word plus the wave that removed it.</summary>
public sealed record WordEntry(string Word, int Wave)
{
    /// <summary>The score contribution: word length × (wave+1) — the combo multiplier of its wave.</summary>
    public int Score => Word.Length * (Wave + 1);

    /// <summary>True for combo waves (0-based wave index ≥ 1) — those get the golden badge.</summary>
    public bool IsCombo => Wave >= 1;

    /// <summary>Wave badge text, 1-based for display ("W2" = the second wave, the first combo wave).</summary>
    public string Badge => $"W{Wave + 1}";

    /// <summary>The word for the monospace column, upper-case.</summary>
    public string WordText => Word.ToUpperInvariant();

    /// <summary>The score-contribution column, e.g. "+12".</summary>
    public string ScoreText => $"+{Score}";
}
