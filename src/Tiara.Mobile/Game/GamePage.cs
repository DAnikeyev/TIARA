using System.Collections.ObjectModel;
using Tiara.Core;
using Tiara.Mobile.Services;

namespace Tiara.Mobile.Game;

/// <summary>
/// The game page (Step 20; trail mode since the <c>word-trail</c> branch): the board,
/// the smart-drop controls (the live LUCK slider and the bottom-row boost toggle —
/// Step 26), the toolbar (New Board / Shuffle / Hint / Settings / Help), the status
/// line (score / words / moves / best and the "no words" hint), the round stats and
/// the scrollable words list — the MAUI twin of the WPF MainWindow. Every traced
/// word and every shuffle runs through <see cref="RunMove"/>, which holds the input
/// lock while the move's event log plays as an animation. Composition (first run and
/// every settings apply) runs on a background thread behind a modal "composing"
/// overlay.
/// </summary>
public sealed class GamePage : ContentPage
{
    /// <summary>Total duration of the score count-up, in ms.</summary>
    private const int ScoreCountUpMs = 400;

    /// <summary>One step of the score count-up, in ms — ~10 interpolated values shown.</summary>
    private const int ScoreStepMs = 40;

    /// <summary>How long the dead-board hint stays red after a Hint on a dead board, in ms.</summary>
    private const int NoMovesFlashMs = 600;

    /// <summary>Viewport height of the words list, in dip (fixed → scrolls internally).</summary>
    private const double WordsListHeight = 130;

    private static readonly Color PageBackground = Color.FromArgb("#FF1B1F27");
    private static readonly Color NoMovesResting = Color.FromArgb("#E8B44D");
    private static readonly Color AlertRed = Color.FromArgb("#F85149");

    private readonly ObservableCollection<WordEntry> _words = new();
    private readonly Label _wordCountLabel = Stat("");
    private readonly BoardView _boardView = new();
    private readonly Label _scoreText = Stat("0");
    private readonly Label _wordsText = Stat("0");
    private readonly Label _movesText = Stat("0");
    private readonly Label _bestText = Stat("0");
    private readonly Label _noMovesHint = Small("");
    private readonly Label _roundStatsBlock = Small("");
    private readonly Slider _luckSlider = new() { Minimum = 0, Maximum = 1, Value = 0.5, ThumbColor = Color.FromArgb("#FFD966") };
    private readonly Label _luckValueText = Stat("0.50");
    private readonly CheckBox _rerollCheckBox = new() { HorizontalOptions = LayoutOptions.Start };
    private readonly CollectionView _wordsList;
    private readonly Grid _composingOverlay;

    private MobileGameComposition? _game;
    private bool _isProcessingMove;
    private bool _isComposing;
    private bool _swapCountsAsMove;
    private int _moveCount;
    private MobileHighScoreEntry _best;
    private string _roundLongestWord = string.Empty;
    private bool _roundOverShown;
    private int _roundWordCount;
    private int _shownScore;
    private int _scoreRun;
    private int _noMovesFlashRun;

    private WordTrailEngine Engine => _game?.Engine
        ?? throw new InvalidOperationException("The game has not been composed yet.");

    public GamePage()
    {
        Title = "TIARA";
        BackgroundColor = PageBackground;

        _noMovesHint.IsVisible = false;
        _noMovesHint.TextColor = NoMovesResting;
        _bestText.Text = (_best = MobileScoreStore.Load()).HighScore.ToString();

        _boardView.TrailSubmitted += path => RequestTrail(path);
        _boardView.Player.WordFormed += OnWordFormed;
        _boardView.Player.MoveCompleted += OnMoveCompleted;

        _luckSlider.ValueChanged += OnLuckChanged;
        _rerollCheckBox.CheckedChanged += OnRerollToggled;

        _wordsList = new CollectionView
        {
            ItemsSource = _words,
            HeightRequest = WordsListHeight,
            BackgroundColor = Color.FromArgb("#FF22262F"),
            ItemTemplate = new DataTemplate(() =>
            {
                var word = new Label
                {
                    FontSize = 14,
                    FontAttributes = FontAttributes.Bold,
                    TextColor = Colors.White,
                    VerticalOptions = LayoutOptions.Center,
                };
                word.SetBinding(Label.TextProperty, nameof(WordEntry.WordText));

                var score = new Label
                {
                    FontSize = 12,
                    TextColor = Color.FromArgb("#FF9E9786"),
                    VerticalOptions = LayoutOptions.Center,
                };
                score.SetBinding(Label.TextProperty, nameof(WordEntry.ScoreText));

                return new StackLayout
                {
                    Orientation = StackOrientation.Horizontal,
                    Padding = new Thickness(10, 3),
                    Spacing = 10,
                    Children = { word, score },
                };
            }),
        };

        _composingOverlay = new Grid
        {
            BackgroundColor = Color.FromArgb("#DD000000"),
            IsVisible = false,
            Children =
            {
                new VerticalStackLayout
                {
                    VerticalOptions = LayoutOptions.Center,
                    HorizontalOptions = LayoutOptions.Center,
                    Spacing = 12,
                    Children =
                    {
                        new ActivityIndicator { IsRunning = true, Color = Color.FromArgb("#FFD966") },
                        new Label
                        {
                            Text = "Composing new dictionary…",
                            TextColor = Colors.White,
                            HorizontalOptions = LayoutOptions.Center,
                        },
                    },
                },
            },
        };

        Content = new Grid
        {
            Children =
            {
                BuildMainLayout(),
                _composingOverlay,
            },
        };

        _ = InitialComposeAsync();
    }

    private IView BuildMainLayout() =>
        new VerticalStackLayout
        {
            Padding = new Thickness(8, 6),
            Spacing = 6,
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children =
                    {
                        new Label
                        {
                            Text = "TIARA",
                            FontSize = 20,
                            FontAttributes = FontAttributes.Bold,
                            TextColor = Color.FromArgb("#FFD966"),
                        },
                        _wordCountLabel,
                    },
                },
                _boardView,
                _noMovesHint,
                BuildStatusRow(),
                BuildSmartDropRow(),
                BuildToolbar(),
                _roundStatsBlock,
                new Label
                {
                    Text = "WORDS THIS ROUND",
                    FontSize = 11,
                    TextColor = Color.FromArgb("#FF9E9786"),
                },
                _wordsList,
            },
        };

    private IView BuildStatusRow() =>
        new HorizontalStackLayout
        {
            Spacing = 14,
            Children =
            {
                StatusPair("Score", _scoreText),
                StatusPair("Words", _wordsText),
                StatusPair("Moves", _movesText),
                StatusPair("Best", _bestText),
            },
        };

    /// <summary>
    /// The live smart-drop controls (Step 26): the LUCK slider writes the engine's
    /// <see cref="WordTrailEngine.Luck"/> between moves — falling letters' bias changes
    /// mid-game, no restart; the bottom-row boost toggle switches
    /// <see cref="WordTrailEngine.MutationMode"/> between the smart reroll and none,
    /// independently of luck.
    /// </summary>
    private IView BuildSmartDropRow() =>
        new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Small("Luck:"),
                _luckSlider,
                _luckValueText,
                Small("Boost:"),
                _rerollCheckBox,
            },
        };

    private static IView StatusPair(string caption, Label value) =>
        new HorizontalStackLayout
        {
            Spacing = 5,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Small(caption),
                value,
            },
        };

    private IView BuildToolbar()
    {
        var newButton = ToolButton("New");
        newButton.Clicked += (_, _) => RestartRound();
        var shuffleButton = ToolButton("Shuffle");
        shuffleButton.Clicked += (_, _) => ShuffleBoard();
        var hintButton = ToolButton("Hint");
        hintButton.Clicked += (_, _) => ShowHint();
        var settingsButton = ToolButton("Settings");
        settingsButton.Clicked += (_, _) => OpenSettings();
        var helpButton = ToolButton("Help");
        helpButton.Clicked += (_, _) => OpenHowToPlay();

        return new HorizontalStackLayout
        {
            Spacing = 8,
            Children = { newButton, shuffleButton, hintButton, settingsButton, helpButton },
        };
    }

    private static Button ToolButton(string text) => new()
    {
        Text = text,
        FontSize = 13,
        TextColor = Colors.White,
        BackgroundColor = Color.FromArgb("#FF3A4150"),
        Padding = new Thickness(12, 8),
    };

    private static Label Stat(string text) => new()
    {
        Text = text,
        FontSize = 14,
        FontAttributes = FontAttributes.Bold,
        TextColor = Colors.White,
    };

    private static Label Small(string text) => new()
    {
        Text = text,
        FontSize = 12,
        TextColor = Color.FromArgb("#FF9E9786"),
        VerticalOptions = LayoutOptions.Center,
    };

    /// <summary>
    /// The startup composition: the bundled assets are copied into the app data
    /// directory (first run), the effective config loaded and the game composed — all
    /// off the UI thread behind the composing overlay. A failure keeps the overlay's
    /// place but shows the error; there is no game to fall back to on the very first run.
    /// </summary>
    private async Task InitialComposeAsync()
    {
        _isComposing = true;
        BeginComposeUi();
        try
        {
            var composed = await Task.Run(async () =>
            {
                await MobileAssetBootstrap.EnsureDataAsync();
                var config = MobileConfigLoader.LoadEffective();
                return MobileGameSetup.Compose(config);
            });

            ApplyComposition(composed);
            RestoreUiState();
        }
        catch (Exception ex) when (ex is ConfigException or IOException)
        {
            await ShowGameErrorAsync(ex, "startup");
        }
        finally
        {
            EndComposeUi();
        }
    }

    /// <summary>The player released a traced trail — submit it as the move.</summary>
    public void RequestTrail(IReadOnlyList<(int Row, int Col)> path) =>
        RunMove(() => Engine.TryWord(path), countsAsPlayerSwap: true);

    private async void RestartRound() => await RestartRoundCoreAsync();

    private async Task RestartRoundCoreAsync()
    {
        if (_isComposing || _game is null)
            return; // a composition is already swapping the game wholesale

        if (Engine.Config.Seed is null)
        {
            // Abort any in-flight playback first: the fresh render below becomes the
            // only visual truth.
            _boardView.Player.Cancel();
            Engine.Restart();
            ResetRoundUi();
            return;
        }

        // A pinned seed replays the seed's first board on every restart, so recompose
        // (the dictionary is cached — this costs one board generation).
        await ComposeAndApplyAsync(Engine.Config, "restart", persist: false);
    }

    /// <summary>
    /// The shuffle command: shuffle re-deals the letters in place (the event log says
    /// nothing about them, so the views adopt the new letters first). In trail mode
    /// there is no auto-clear — the fresh layout may contain dormant words, which is
    /// simply part of the puzzle.
    /// </summary>
    public void ShuffleBoard() =>
        RunMove(() =>
        {
            var events = Engine.Shuffle();
            _boardView.SyncTileLetters(Engine.Board);
            return events;
        });

    /// <summary>
    /// The Hint command: pure advice. On a live board the engine solver's
    /// <see cref="WordTrailEngine.FindAnyWord"/> path pulses on the board — board,
    /// score and move counter never change; on a dead board the no-words hint flashes
    /// red.
    /// </summary>
    public void ShowHint()
    {
        if (_isProcessingMove || _boardView.IsInputLocked || _game is null)
            return;

        if (Engine.FindAnyWord() is not { } hint)
        {
            _ = FlashNoMovesHintAsync();
            return;
        }

        _ = _boardView.ShowHintFlash(hint.Path);
    }

    /// <summary>
    /// The dead-board answer to Hint: the no-words text turns alert red for
    /// <see cref="NoMovesFlashMs"/> ms, then returns to its resting amber.
    /// Generation-guarded: a newer flash supersedes a running one.
    /// </summary>
    private async Task FlashNoMovesHintAsync()
    {
        var run = ++_noMovesFlashRun;
        _noMovesHint.IsVisible = true; // a dead board shows it anyway — belt and braces
        _noMovesHint.TextColor = AlertRed;
        await Task.Delay(NoMovesFlashMs);
        if (run != _noMovesFlashRun)
            return;

        _noMovesHint.TextColor = NoMovesResting;
        UpdateNoMovesHint();
    }

    private async void OpenSettings()
    {
        if (_isComposing || _game is null)
            return; // an apply is already composing — belt and braces

        await Navigation.PushAsync(new SettingsPage(Engine.Config, ApplySettingsAsync));
    }

    /// <summary>
    /// The Help command: pushes the rules page — the mobile twin of the WPF How to
    /// Play dialog. Pure text; the game is untouched.
    /// </summary>
    private void OpenHowToPlay()
    {
        if (_isComposing || _game is null)
            return;

        _ = Navigation.PushAsync(new HowToPlayPage(Engine.Config.MinWordLength));
    }

    /// <summary>
    /// The settings-apply path once a validated config exists: persist it, compose a
    /// fresh game off the UI thread, apply it as a fresh round. Re-entrant calls while
    /// a composition is in flight return immediately.
    /// </summary>
    public Task ApplySettingsAsync(GameConfig config) =>
        ComposeAndApplyAsync(config, "applying settings", persist: true);

    /// <summary>
    /// Compose-then-apply, shared by settings and seeded restart. The composition runs
    /// on a background thread behind the composing overlay; the old game is NOT torn
    /// down while the new one builds. Expected failures (<see cref="ConfigException"/>,
    /// <see cref="IOException"/>) restore the UI first and then surface the error; the
    /// running game keeps playing.
    /// </summary>
    private async Task ComposeAndApplyAsync(GameConfig config, string errorAction, bool persist)
    {
        if (_isComposing || _game is null)
            return;

        _isComposing = true;
        BeginComposeUi();
        try
        {
            var composed = await Task.Run(() => MobileGameSetup.Compose(config)); // resumes on the UI thread
            if (persist)
                ConfigStore.Save(config, MobilePaths.UserConfigPath);
            ApplyComposition(composed); // always a fresh round — no confirmation (prototype)
        }
        catch (Exception ex) when (ex is ConfigException or IOException)
        {
            EndComposeUi(); // restore the old game's controls before the dialog covers them
            await ShowGameErrorAsync(ex, errorAction);
            return;
        }
        finally
        {
            EndComposeUi(); // idempotent: a no-op when the error path already restored
        }
    }

    /// <summary>The composing state: board locked, toolbar-adjacent input blocked by the overlay, status up.</summary>
    private void BeginComposeUi()
    {
        _boardView.IsInputLocked = true;
        _composingOverlay.IsVisible = true;
    }

    /// <summary>
    /// Ends the composing state. Idempotent, so the error path can restore the UI
    /// before its dialog and the finally clause follows as a harmless no-op. Clearing
    /// the input lock here also covers the move that was still animating when
    /// composing began (its own finally defers to this).
    /// </summary>
    private void EndComposeUi()
    {
        if (!_isComposing)
            return;

        _isComposing = false;
        _boardView.IsInputLocked = false;
        _composingOverlay.IsVisible = false;
    }

    /// <summary>
    /// Swaps in a newly composed game: abort any in-flight playback, adopt the engine
    /// (timings included), point the smart-drop controls at it, re-render the board
    /// wholesale (sizes may differ), reset the round UI and refresh the word count
    /// header.
    /// </summary>
    private void ApplyComposition(MobileGameComposition game)
    {
        _boardView.Player.Cancel();
        _game = game;
        _boardView.Player.Timings = Engine.Config.AnimationMs;
        _boardView.DiagonalStepsAllowed = Engine.Config.AllowDiagonals;
        SyncSmartDropControls();
        ResetRoundUi();
        FitBoardToScreen();
        _wordCountLabel.Text = $"{game.WordCount:N0} words";
    }

    /// <summary>
    /// Scales the board down (never up) when it would not fit the screen width — big
    /// boards stay fully visible and every gesture keeps working through the transform.
    /// </summary>
    private void FitBoardToScreen()
    {
        var boardWidth = Engine.Config.BoardSize * TileVisual.CellSize;
        var display = DeviceDisplay.MainDisplayInfo;
        var screenDip = display.Width / display.Density;
        var available = screenDip - 16; // page padding
        _boardView.Scale = boardWidth > available ? Math.Max(0.3, available / boardWidth) : 1;
    }

    /// <summary>
    /// Round reset shared by restart and settings-apply: fresh visuals, zeroed
    /// per-round stats — the words list, the move counter, the round word total and
    /// the round summary (longest word / dead-board banner latch) all start over, and
    /// the emptied round summary is persisted. The all-time Best is deliberately
    /// untouched: the record survives rounds and sessions alike.
    /// </summary>
    private void ResetRoundUi()
    {
        _words.Clear();
        _roundWordCount = 0;
        _moveCount = 0;
        _roundLongestWord = string.Empty;
        _roundOverShown = false;
        UpdateRoundStats();
        PersistUiState();
        _boardView.RenderBoard(Engine.Board); // sweeps the banners with the old round's popups
        UpdateStatusBar(Engine.Score);
        UpdateNoMovesHint();
    }

    /// <summary>
    /// Runs one engine call and plays its event log as an animation, holding the
    /// input lock for the whole playback. Re-entry (rapid traces, Shuffle during a
    /// move) returns immediately; the board routes taps while locked to the player's
    /// skip, which finishes the move instantly. Only the traced-word call site passes
    /// <paramref name="countsAsPlayerSwap"/> — that flag is what lets
    /// <see cref="OnMoveCompleted"/> tell a real move apart from a shuffle's log.
    /// </summary>
    /// <remarks>
    /// The words list is per-round: it accumulates every word the player traced (the
    /// engine plays single-word moves in trail mode), and a round reset empties it.
    /// </remarks>
    private async void RunMove(Func<IReadOnlyList<IEngineEvent>> play, bool countsAsPlayerSwap = false)
    {
        if (_isProcessingMove || _isComposing || _game is null)
            return;

        _isProcessingMove = true;
        _swapCountsAsMove = countsAsPlayerSwap;
        _boardView.IsInputLocked = true;
        try
        {
            await _boardView.Player.PlayAsync(play());
        }
        finally
        {
            _isProcessingMove = false;
            _swapCountsAsMove = false;
            if (!_isComposing)
                _boardView.IsInputLocked = false; // while composing, EndComposeUi owns the lock
        }
    }

    private void OnWordFormed(string word, int wave)
    {
        _words.Add(new WordEntry(word));
        _roundWordCount++;
        _wordsText.Text = _roundWordCount.ToString();
        if (word.Length > _roundLongestWord.Length)
            _roundLongestWord = word;
        UpdateRoundStats();
    }

    private void OnMoveCompleted(MoveResult result)
    {
        // Only a successful traced word is a "move" — a shuffle's log is always
        // successful but is not the player's doing, and a rejected trail never counts.
        if (result.Success && _swapCountsAsMove)
        {
            _moveCount++;
            _movesText.Text = _moveCount.ToString();
        }

        UpdateRoundStats();
        UpdateStatusBar(result.Score);
        UpdateHighScore(result.Score);
        // The engine board is final by now (stateless per move), so this is the cheap,
        // safe moment to detect a dead board and persist the round summary.
        UpdateNoMovesHint();
        PersistUiState();
    }

    /// <summary>
    /// Shows or hides the "no words" hint per <see cref="WordTrailEngine.HasAnyWord"/>,
    /// and gives a dead board its moment: the round-over banner with the closing
    /// summary, once per dead episode (see <see cref="_roundOverShown"/>). A live board
    /// re-arms the latch, and the wholesale re-render of a round reset sweeps the
    /// banner — the "dismissed by restart/shuffle" contract.
    /// </summary>
    private void UpdateNoMovesHint()
    {
        if (_game is null)
            return;

        if (Engine.HasAnyWord())
        {
            _noMovesHint.IsVisible = false;
            _roundOverShown = false; // a live board may die again later — that earns a new banner
            return;
        }

        _noMovesHint.IsVisible = true;
        _noMovesHint.Text = "No words left — round over. Shuffle or New!";
        if (_roundOverShown)
            return;

        _roundOverShown = true;
        _boardView.ShowRoundOverBanner("No words left — round over.", RoundSummary());
    }

    /// <summary>Refreshes the stats block from the per-round fields.</summary>
    private void UpdateRoundStats()
    {
        var longest = _roundLongestWord.Length > 0
            ? $"{_roundLongestWord.ToUpperInvariant()} ({_roundLongestWord.Length})"
            : "—";
        _roundStatsBlock.Text = $"Words {_roundWordCount} · Moves {_moveCount} · Longest {longest}";
    }

    /// <summary>The dead-board banner's closing line: the round's headline records.</summary>
    private string RoundSummary()
    {
        var longest = _roundLongestWord.Length > 0 ? _roundLongestWord.ToUpperInvariant() : "—";
        return $"Score {Engine.Score} · longest {longest}";
    }

    /// <summary>
    /// The write-through: a finished move whose score exceeds the stored best becomes
    /// the new entry — the score outright, the longest-word best as the merged maximum
    /// — persisted (exactly one write per record-breaking move), reflected in the
    /// status line's Best, and celebrated with the one-time golden banner.
    /// </summary>
    private void UpdateHighScore(int score)
    {
        if (score <= _best.HighScore)
            return;

        _best = new MobileHighScoreEntry(
            score,
            _best.BestCombo,
            _roundLongestWord.Length > _best.LongestWord.Length ? _roundLongestWord : _best.LongestWord);
        MobileScoreStore.Save(_best);
        _bestText.Text = _best.HighScore.ToString();
        _boardView.ShowNewBestBanner();
    }

    /// <summary>Starts the score count-up.</summary>
    private void UpdateStatusBar(int score) => StartScoreCountUp(score);

    /// <summary>Kicks off (or supersedes) the count-up: the newest call owns the score text.</summary>
    private void StartScoreCountUp(int target) =>
        _ = CountUpScoreAsync(++_scoreRun, _shownScore, target);

    /// <summary>
    /// Steps the score text from <paramref name="from"/> to <paramref name="to"/> over
    /// ~<see cref="ScoreCountUpMs"/> ms — a plain await loop, so no timer exists to
    /// clean up. The newest run always ends on its exact target: the engine score from
    /// <see cref="MoveFinished"/> is authoritative.
    /// </summary>
    private async Task CountUpScoreAsync(int run, int from, int to)
    {
        if (from == to)
        {
            _shownScore = to;
            _scoreText.Text = to.ToString();
            return;
        }

        var steps = Math.Max(1, ScoreCountUpMs / ScoreStepMs);
        for (var step = 1; step <= steps; step++)
        {
            await Task.Delay(ScoreStepMs);
            if (run != _scoreRun)
                return; // superseded by a newer update — it owns the text now

            _shownScore = (int)Math.Round(from + (to - (double)from) * step / steps);
            _scoreText.Text = _shownScore.ToString();
        }

        if (run != _scoreRun)
            return;

        _shownScore = to;
        _scoreText.Text = to.ToString();
    }

    /// <summary>
    /// Restores the persisted round summary after the initial composition: the previous
    /// session's words/moves/longest show on the stats block until the first move of
    /// the new round replaces them (the board itself starts fresh — see
    /// <see cref="MobileUiStateStore"/> for why).
    /// </summary>
    private void RestoreUiState()
    {
        var state = MobileUiStateStore.Load();
        if (state.Words == 0 && state.Moves == 0 && state.LongestWord.Length == 0)
            return;

        _roundWordCount = state.Words;
        _moveCount = state.Moves;
        _roundLongestWord = state.LongestWord;
        _movesText.Text = _moveCount.ToString();
        _wordsText.Text = _roundWordCount.ToString();
        UpdateRoundStats();
    }

    /// <summary>Persists the current round summary (the thin mobile ui-state).</summary>
    private void PersistUiState() =>
        MobileUiStateStore.Save(new MobileUiState(
            _roundWordCount, _moveCount, 0, _roundLongestWord, DateTime.UtcNow));

    /// <summary>Surfaces a compose/persist failure without crashing; the running game is untouched.</summary>
    private async Task ShowGameErrorAsync(Exception ex, string action) =>
        await DisplayAlert(
            "TIARA — configuration error",
            $"{ex.Message}\n\nThe current game keeps running; {action} was cancelled.",
            "OK");

    /// <summary>
    /// Step 26: the luck slider writes the engine's live
    /// <see cref="WordTrailEngine.Luck"/> between moves — the falling letters' bias
    /// changes mid-game, no restart needed. The value text tracks the thumb.
    /// </summary>
    private void OnLuckChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_game is null)
            return; // the slider's initial value fires before the first composition lands

        var luck = Math.Clamp(e.NewValue, 0, 1);
        Engine.Luck = luck;
        _luckValueText.Text = luck.ToString("0.00");
    }

    /// <summary>
    /// Step 26: the bottom-row boost toggle switches the engine's live
    /// <see cref="WordTrailEngine.MutationMode"/> between the smart reroll and none —
    /// independent of luck.
    /// </summary>
    private void OnRerollToggled(object? sender, CheckedChangedEventArgs e)
    {
        if (_game is null)
            return;

        Engine.MutationMode = e.Value ? MutationMode.SmartBottomRow : MutationMode.None;
    }

    /// <summary>Points the smart-drop controls at the freshly composed engine (the saved config carries both values).</summary>
    private void SyncSmartDropControls()
    {
        _luckSlider.Value = Engine.Luck;
        _luckValueText.Text = Engine.Luck.ToString("0.00");
        _rerollCheckBox.IsChecked = Engine.MutationMode == MutationMode.SmartBottomRow;
    }
}

/// <summary>One row of the words list: the traced word and its points.</summary>
public sealed record WordEntry(string Word)
{
    /// <summary>One point per letter — the trail engine's scoring.</summary>
    public int Score => Word.Length;

    /// <summary>The word for the bold column, upper-case.</summary>
    public string WordText => Word.ToUpperInvariant();

    /// <summary>The score-contribution column, e.g. "+6".</summary>
    public string ScoreText => $"+{Score}";
}
