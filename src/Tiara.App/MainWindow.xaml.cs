using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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

    private GameComposition _game;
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

    /// <summary>The last score value written to the bar (the count-up's starting point).</summary>
    private int _shownScore;

    /// <summary>Generation of the running count-up; bumping it retires the previous run.</summary>
    private int _scoreRun;

    /// <summary>Generation of the running dead-board hint flash; bumping it retires the previous run.</summary>
    private int _noMovesFlashRun;

    /// <summary>The no-moves hint's resting brush (captured from XAML) — where the red flash returns to.</summary>
    private readonly Brush _noMovesRestingBrush;

    private GameEngine Engine => _game.Engine;

    /// <summary>The window takes its fully composed game (built by <see cref="GameSetup"/> in App).</summary>
    public MainWindow(GameComposition game)
    {
        InitializeComponent();
        _game = game ?? throw new ArgumentNullException(nameof(game));
        _noMovesRestingBrush = NoMovesHint.Foreground;

        WordsList.ItemsSource = _words;
        Board.SwapRequested += OnSwapRequested;
        Board.Player.WordFormed += OnWordFormed;
        Board.Player.WaveChanged += OnWaveChanged;
        Board.Player.MoveCompleted += OnMoveCompleted;
        ApplyComposition(_game);
    }

    private void OnSwapRequested(object? sender, SwapRequestedEventArgs e) =>
        RunMove(() => Engine.TrySwap((e.A.Row, e.A.Col), (e.B.Row, e.B.Col)), countsAsPlayerSwap: true);

    private void OnRestartClick(object sender, RoutedEventArgs e) => RestartRound();

    private void OnShuffleClick(object sender, RoutedEventArgs e) => ShuffleBoard();

    private void OnHintClick(object sender, RoutedEventArgs e) => ShowHint();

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
            var composed = await Task.Run(() => GameSetup.Compose(config)); // resumes on the UI thread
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

    private async void RestartRound()
    {
        if (_isComposing)
            return; // a composition is already swapping the game wholesale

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

    private void ShuffleBoard() =>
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
    /// The Hint command (Step 12, Game menu / H): pure advice. On a live board the
    /// engine's <see cref="GameEngine.FindAnyValidSwap"/> pair pulses on the board
    /// (<see cref="BoardControl.ShowHintPulse"/>) — board, score and move counter
    /// never change; on a dead board the status bar's no-moves hint flashes red
    /// (<see cref="FlashNoMovesHintAsync"/>). Ignored while a move is playing (the
    /// input lock), so a hint can never interleave with move animations.
    /// </summary>
    public void ShowHint()
    {
        if (_isProcessingMove || Board.IsInputLocked)
            return;

        if (Engine.FindAnyValidSwap() is not { } swap)
        {
            _ = FlashNoMovesHintAsync();
            return;
        }

        _ = Board.ShowHintPulse(swap.A, swap.B);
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
    /// (timings included), re-render the board wholesale (sizes may differ), reset the
    /// round UI and re-title the window to the new dictionary size.
    /// </summary>
    private void ApplyComposition(GameComposition game)
    {
        Board.Player.Cancel();
        _game = game;
        Board.Player.Timings = Engine.Config.AnimationMs;
        ResetRoundUi();
        Title = $"TIARA — {game.WordCount:N0} words";
        AppliedCompositions++;
    }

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

    /// <summary>Round reset shared by restart and settings-apply: fresh visuals, zeroed stats.</summary>
    private void ResetRoundUi()
    {
        _words.Clear();
        WordsText.Text = _words.Count.ToString();
        _moveCount = 0;
        MovesText.Text = "0";
        Board.RenderBoard(Engine.Board);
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
    private async void RunMove(Func<IReadOnlyList<IEngineEvent>> play, bool countsAsPlayerSwap = false)
    {
        if (_isProcessingMove || _isComposing)
            return;

        _isProcessingMove = true;
        _swapCountsAsMove = countsAsPlayerSwap;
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
        WordsText.Text = _words.Count.ToString();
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

        UpdateStatusBar(result.Score, result.ComboDepth);
        // The engine board is final by now (stateless per move), so this is the cheap,
        // safe moment to detect a dead board.
        UpdateNoMovesHint();
    }

    /// <summary>Shows or hides the status bar's "no moves" hint per <see cref="GameEngine.HasAnyValidSwap"/>.</summary>
    private void UpdateNoMovesHint() =>
        NoMovesHint.Visibility = Engine.HasAnyValidSwap() ? Visibility.Collapsed : Visibility.Visible;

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

    /// <summary>Surfaces a compose/persist failure without crashing; the running game is untouched.</summary>
    private static void ShowGameError(Exception ex, string action) =>
        MessageBox.Show(
            $"{ex.Message}\n\nThe current game keeps running; {action} was cancelled.",
            "TIARA — configuration error", MessageBoxButton.OK, MessageBoxImage.Warning);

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
