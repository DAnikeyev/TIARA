using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// The game window: toolbar (Restart / Shuffle / Settings placeholder / score /
/// combo), the <see cref="BoardControl"/>, and the list of words found so far.
/// Orchestrates the engine: every player swap and every shuffle runs through
/// <see cref="RunMove"/>, which holds the input lock for the duration (Step 07 will
/// stretch that across animated playback) and then feeds the move's event log to
/// <see cref="ProcessMoveEvents"/> — the instant, animation-free processor of Step 06.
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
        Board.RenderBoard(_engine.Board);
        UpdateStatusBar(_engine.Score, comboDepth: 0);
    }

    private void OnSwapRequested(object? sender, SwapRequestedEventArgs e) =>
        RunMove(() => _engine.TrySwap((e.A.Row, e.A.Col), (e.B.Row, e.B.Col)));

    private void OnRestartClick(object sender, RoutedEventArgs e)
    {
        _engine.Restart();
        _words.Clear();
        Board.RenderBoard(_engine.Board);
        UpdateStatusBar(_engine.Score, comboDepth: 0);
    }

    private void OnShuffleClick(object sender, RoutedEventArgs e) =>
        RunMove(_engine.Shuffle); // shuffle can auto-clear words; same pipeline as a swap

    /// <summary>
    /// Runs one engine call under the input lock and instantly processes its event
    /// log. The flag is the Step 07 hand-off: an animation player will keep the lock
    /// held across the animated playback instead of just this synchronous call.
    /// </summary>
    private void RunMove(Func<IReadOnlyList<IEngineEvent>> play)
    {
        if (_isProcessingMove)
            return;

        _isProcessingMove = true;
        Board.IsInputLocked = true;
        try
        {
            ProcessMoveEvents(play());
        }
        finally
        {
            _isProcessingMove = false;
            Board.IsInputLocked = false;
        }
    }

    /// <summary>
    /// Instant (Step 06) processing of a move's event log: one pass collects the
    /// found words (word text + wave index, from <see cref="WaveStarted"/> /
    /// <see cref="TilesRemoved"/>) into the side list and updates the score / combo
    /// display from <see cref="MoveFinished"/>; then the board snaps to the engine's
    /// final state. Step 07 replaces the final snap with sequenced per-event
    /// animations driven by this same log.
    /// </summary>
    private void ProcessMoveEvents(IReadOnlyList<IEngineEvent> events)
    {
        var wave = 0;
        foreach (var evt in events)
        {
            switch (evt)
            {
                case WaveStarted started:
                    wave = started.Index; // index of the wave the next removals belong to (0-based)
                    break;
                case TilesRemoved removed:
                    // Every tile of a word carries that word; distinct keeps one entry
                    // per word in discovery order (overlapping words may co-exist).
                    foreach (var word in removed.Tiles.Select(t => t.Word).Distinct())
                        _words.Add(new WordEntry(word, wave));
                    break;
                case MoveFinished finished:
                    UpdateStatusBar(finished.Result.Score, finished.Result.ComboDepth);
                    break;
            }
        }

        Board.ApplyMoveEvents(events, _engine.Board);
    }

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
