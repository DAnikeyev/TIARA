using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// The game window: toolbar (Restart / Shuffle / Settings placeholder / score /
/// combo), the <see cref="BoardControl"/>, and the list of words found so far.
/// Every player swap and every shuffle runs through <see cref="RunMove"/>, which
/// holds the input lock while the move's event log plays as an animation
/// (<see cref="AnimationPlayer.PlayAsync"/>) — words join the side list as their
/// removal waves animate, the combo indicator ticks up per wave, and score/combo
/// settle when <see cref="MoveFinished"/> plays. All awaits are on the UI thread.
/// </summary>
public partial class MainWindow : Window
{
    private readonly GameEngine _engine;
    private readonly ObservableCollection<WordEntry> _words = new();
    private bool _isProcessingMove;

    /// <summary>The window takes its fully composed engine (built in App.OnStartup).</summary>
    public MainWindow(GameEngine engine)
    {
        InitializeComponent();
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));

        WordsList.ItemsSource = _words;
        Board.SwapRequested += OnSwapRequested;
        Board.Player.Timings = _engine.Config.AnimationMs;
        Board.Player.WordFormed += OnWordFormed;
        Board.Player.WaveChanged += OnWaveChanged;
        Board.Player.MoveCompleted += OnMoveCompleted;
        Board.RenderBoard(_engine.Board);
        UpdateStatusBar(_engine.Score, comboDepth: 0);
    }

    private void OnSwapRequested(object? sender, SwapRequestedEventArgs e) =>
        RunMove(() => _engine.TrySwap((e.A.Row, e.A.Col), (e.B.Row, e.B.Col)));

    private void OnRestartClick(object sender, RoutedEventArgs e)
    {
        // Abort any in-flight playback first: the loop exits without touching the
        // canvas again, and the fresh render below becomes the only visual truth.
        Board.Player.Cancel();
        _engine.Restart();
        _words.Clear();
        Board.RenderBoard(_engine.Board);
        UpdateStatusBar(_engine.Score, comboDepth: 0);
    }

    private void OnShuffleClick(object sender, RoutedEventArgs e) =>
        RunMove(() =>
        {
            // Shuffle keeps tile ids/positions but re-deal the letters in place, and its
            // event log (the auto-clear cascade) says nothing about them — so the views
            // adopt the new letters before the cascade plays.
            var events = _engine.Shuffle();
            Board.SyncTileLetters(_engine.Board);
            return events;
        });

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

    private void OnWordFormed(string word, int wave) => _words.Add(new WordEntry(word, wave));

    private void OnWaveChanged(int wave)
    {
        // Wave 0 is the move's first match — no combo yet; wave 1+ deserves the "×N" flash.
        if (wave > 0)
            ComboText.Text = $"×{wave + 1}";
    }

    private void OnMoveCompleted(MoveResult result) => UpdateStatusBar(result.Score, result.ComboDepth);

    /// <summary>Refreshes the score and the combo indicator (×N for multi-wave moves, "—" otherwise).</summary>
    private void UpdateStatusBar(int score, int comboDepth)
    {
        ScoreText.Text = score.ToString();
        // ComboDepth counts waves beyond the first, so 1 means two waves → ×2.
        ComboText.Text = comboDepth > 0 ? $"×{comboDepth + 1}" : "—";
    }
}

/// <summary>One row of the words-found list: the word plus the wave that removed it.</summary>
public sealed record WordEntry(string Word, int Wave)
{
    /// <summary>Display text, e.g. "W1  LASER" (wave indices are 0-based in the events).</summary>
    public string Display => $"W{Wave}  {Word.ToUpperInvariant()}";
}
