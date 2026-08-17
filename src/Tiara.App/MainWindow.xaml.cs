using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// The game window: an application <see cref="System.Windows.Controls.Menu"/> (Game:
/// New Board / Shuffle / Settings / Exit; Help: How to Play / About), the
/// <see cref="BoardControl"/>, the list of words found so far, and a status bar
/// (score / combo / words count on the left; the keyboard cheatsheet and the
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
public partial class MainWindow : Window
{
    /// <summary>Total duration of the score count-up, in ms.</summary>
    private const int ScoreCountUpMs = 400;

    /// <summary>One step of the score count-up, in ms — ~10 interpolated values shown.</summary>
    private const int ScoreStepMs = 40;

    private GameComposition _game;
    private readonly ObservableCollection<WordEntry> _words = new();
    private bool _isProcessingMove;

    /// <summary>The last score value written to the bar (the count-up's starting point).</summary>
    private int _shownScore;

    /// <summary>Generation of the running count-up; bumping it retires the previous run.</summary>
    private int _scoreRun;

    private GameEngine Engine => _game.Engine;

    /// <summary>The window takes its fully composed game (built by <see cref="GameSetup"/> in App).</summary>
    public MainWindow(GameComposition game)
    {
        InitializeComponent();
        _game = game ?? throw new ArgumentNullException(nameof(game));

        WordsList.ItemsSource = _words;
        Board.SwapRequested += OnSwapRequested;
        Board.Player.WordFormed += OnWordFormed;
        Board.Player.WaveChanged += OnWaveChanged;
        Board.Player.MoveCompleted += OnMoveCompleted;
        ApplyComposition(_game);
    }

    private void OnSwapRequested(object? sender, SwapRequestedEventArgs e) =>
        RunMove(() => Engine.TrySwap((e.A.Row, e.A.Col), (e.B.Row, e.B.Col)));

    private void OnRestartClick(object sender, RoutedEventArgs e) => RestartRound();

    private void OnShuffleClick(object sender, RoutedEventArgs e) => ShuffleBoard();

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(Engine.Config) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is not { } config)
            return; // cancelled → discard

        GameComposition composed;
        try
        {
            // Compose first: a broken word-list path must not destroy the running game.
            // Only when the whole game builds does the config get persisted and applied.
            composed = GameSetup.Compose(config);
            ConfigStore.Save(config, AppConfigLoader.UserConfigPath);
        }
        catch (Exception ex) when (ex is ConfigException or IOException)
        {
            ShowGameError(ex, "applying settings");
            return;
        }

        ApplyComposition(composed); // always a fresh round — no confirmation (prototype)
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
    /// shuffles — the same code paths as the menu items (which show the gestures as
    /// <c>InputGestureText</c>). Any modifier combination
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
    }

    private void RestartRound()
    {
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
        // (the dictionary is cached — this costs one board generation). If the word
        // list vanished since startup, the current game keeps running.
        try
        {
            ApplyComposition(GameSetup.Compose(Engine.Config));
        }
        catch (Exception ex) when (ex is ConfigException or IOException)
        {
            ShowGameError(ex, "restart");
        }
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
    }

    /// <summary>Round reset shared by restart and settings-apply: fresh visuals, zeroed stats.</summary>
    private void ResetRoundUi()
    {
        _words.Clear();
        WordsText.Text = _words.Count.ToString();
        Board.RenderBoard(Engine.Board);
        UpdateStatusBar(Engine.Score, comboDepth: 0);
        UpdateNoMovesHint();
    }

    /// <summary>
    /// Runs one engine call and plays its event log as an animation, holding the
    /// input lock for the whole playback. Re-entry (rapid clicks, Shuffle during a
    /// move) returns immediately; the board routes clicks while locked to the
    /// player's skip, which finishes the move instantly.
    /// </summary>
    private async void RunMove(Func<IReadOnlyList<IEngineEvent>> play)
    {
        if (_isProcessingMove)
            return;

        _isProcessingMove = true;
        Board.IsInputLocked = true;
        try
        {
            await Board.Player.PlayAsync(play());
        }
        finally
        {
            _isProcessingMove = false;
            Board.IsInputLocked = false;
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
