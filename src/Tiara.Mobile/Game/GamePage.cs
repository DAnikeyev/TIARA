using System.Collections.ObjectModel;
using Tiara.Core;
using Tiara.Mobile.Services;

namespace Tiara.Mobile.Game;

/// <summary>
/// The game page (Step 20): the board, the toolbar (New Board / Shuffle / Hint /
/// Settings), the status line (score / combo / moves / best and the "no moves" hint),
/// the round stats and the scrollable "last combo" words list — the MAUI twin of the
/// WPF MainWindow. Every player swap and every shuffle runs through <see cref="RunMove"/>,
/// which holds the input lock while the move's event log plays as an animation; words
/// join the list as their removal waves animate, and score/combo settle when
/// <see cref="MoveFinished"/> plays. Composition (first run and every settings apply)
/// runs on a background thread behind a modal "composing" overlay.
/// </summary>
public sealed class GamePage : ContentPage
{
    /// <summary>Total duration of the score count-up, in ms.</summary>
    private const int ScoreCountUpMs = 400;

    /// <summary>One step of the score count-up, in ms — ~10 interpolated values shown.</summary>
    private const int ScoreStepMs = 40;

    /// <summary>How long the dead-board hint stays red after a Hint on a dead board, in ms.</summary>
    private const int NoMovesFlashMs = 600;

    /// <summary>Viewport height of the last-combo words list, in dip (fixed → scrolls internally).</summary>
    private const double WordsListHeight = 130;

    private static readonly Color PageBackground = Color.FromArgb("#FF1B1F27");
    private static readonly Color NoMovesResting = Color.FromArgb("#E8B44D");
    private static readonly Color AlertRed = Color.FromArgb("#F85149");

    private readonly ObservableCollection<WordEntry> _words = new();
    private readonly Label _wordCountLabel = Stat("");
    private readonly BoardView _boardView = new();
    private readonly Label _scoreText = Stat("0");
    private readonly Label _comboText = Stat("—");
    private readonly Label _movesText = Stat("0");
    private readonly Label _bestText = Stat("0");
    private readonly Label _noMovesHint = Small("");
    private readonly Label _roundStatsBlock = Small("");
    private readonly CollectionView _wordsList;
    private readonly Grid _composingOverlay;

    private MobileGameComposition? _game;
    private bool _isProcessingMove;
    private bool _isComposing;
    private bool _swapCountsAsMove;
    private int _moveCount;
    private MobileHighScoreEntry _best;
    private int _roundBestCombo;
    private string _roundLongestWord = string.Empty;
    private bool _roundOverShown;
    private int _roundWordCount;
    private int _shownScore;
    private int _scoreRun;
    private int _noMovesFlashRun;

    private GameEngine Engine => _game?.Engine
        ?? throw new InvalidOperationException("The game has not been composed yet.");

    public GamePage()
    {
        Title = "TIARA";
        BackgroundColor = PageBackground;

        _noMovesHint.IsVisible = false;
        _noMovesHint.TextColor = NoMovesResting;
        _bestText.Text = (_best = MobileScoreStore.Load()).HighScore.ToString();

        _boardView.SwapRequested += (a, b) => RequestSwap(a, b);
        _boardView.Player.WordFormed += OnWordFormed;
        _boardView.Player.WaveChanged += OnWaveChanged;
        _boardView.Player.MoveCompleted += OnMoveCompleted;

        _wordsList = new CollectionView
        {
            ItemsSource = _words,
            HeightRequest = WordsListHeight,
            BackgroundColor = Color.FromArgb("#FF22262F"),
            ItemTemplate = new DataTemplate(() =>
            {
                var badge = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center };
                badge.SetBinding(Label.TextProperty, nameof(WordEntry.Badge));
                badge.SetBinding(Label.TextColorProperty, nameof(WordEntry.BadgeColor));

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
                    Children = { badge, word, score },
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
                BuildToolbar(),
                _roundStatsBlock,
                new Label
                {
                    Text = "LAST COMBO",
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
                StatusPair("Combo", _comboText),
                StatusPair("Moves", _movesText),
                StatusPair("Best", _bestText),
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

    /// <summary>The player asked for a swap of two orthogonally adjacent cells (tap or swipe).</summary>
    public void RequestSwap((int Row, int Col) a, (int Row, int Col) b) =>
        RunMove(() => Engine.TrySwap(a, b), countsAsPlayerSwap: true);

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
    /// nothing about them, so the views adopt the new letters first) and then the
    /// auto-clear cascade plays as a regular move.
    /// </summary>
    public void ShuffleBoard() =>
        RunMove(() =>
        {
            var events = Engine.Shuffle();
            _boardView.SyncTileLetters(Engine.Board);
            return events;
        });

    /// <summary>
    /// The Hint command: pure advice. On a live board the engine's
    /// <see cref="GameEngine.FindAnyValidSwap"/> pair pulses on the board — board, score
    /// and move counter never change; on a dead board the no-moves hint flashes red.
    /// </summary>
    public void ShowHint()
    {
        if (_isProcessingMove || _boardView.IsInputLocked || _game is null)
            return;

        if (Engine.FindAnyValidSwap() is not { } swap)
        {
            _ = FlashNoMovesHintAsync();
            return;
        }

        _ = _boardView.ShowHintPulse(swap.A, swap.B);
    }

    /// <summary>
    /// The dead-board answer to Hint: the no-moves text turns alert red for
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
    /// The Help command (Step 23): pushes the rules page — the mobile twin of the
    /// WPF How to Play dialog, including the note that combos and bent word paths
    /// are toggleable in Settings. Pure text; the game is untouched.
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
    /// (timings included), re-render the board wholesale (sizes may differ), reset the
    /// round UI and refresh the word count header.
    /// </summary>
    private void ApplyComposition(MobileGameComposition game)
    {
        _boardView.Player.Cancel();
        _game = game;
        _boardView.Player.Timings = Engine.Config.AnimationMs;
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
    /// the round summary (best combo / longest word / dead-board banner latch) all
    /// start over, and the emptied round summary is persisted. The all-time Best is
    /// deliberately untouched: the record survives rounds and sessions alike.
    /// </summary>
    private void ResetRoundUi()
    {
        _words.Clear();
        _roundWordCount = 0;
        _moveCount = 0;
        _roundBestCombo = 0;
        _roundLongestWord = string.Empty;
        _roundOverShown = false;
        UpdateRoundStats();
        PersistUiState();
        _boardView.RenderBoard(Engine.Board); // sweeps the banners with the old round's popups
        UpdateStatusBar(Engine.Score, comboDepth: 0);
        UpdateNoMovesHint();
    }

    /// <summary>
    /// Runs one engine call and plays its event log as an animation, holding the
    /// input lock for the whole playback. Re-entry (rapid taps, Shuffle during a move)
    /// returns immediately; the board routes taps while locked to the player's skip,
    /// which finishes the move instantly. Only the player-swap call site passes
    /// <paramref name="countsAsPlayerSwap"/> — that flag is what lets
    /// <see cref="OnMoveCompleted"/> tell a real move apart from a shuffle's
    /// always-successful auto-clear log.
    /// </summary>
    /// <remarks>
    /// The words list is "last combo": it is emptied at the start of every move and
    /// shuffle (failed swaps included), so it always shows exactly the most recent
    /// move's words/waves; the round totals live in <see cref="_roundWordCount"/>.
    /// </remarks>
    private async void RunMove(Func<IReadOnlyList<IEngineEvent>> play, bool countsAsPlayerSwap = false)
    {
        if (_isProcessingMove || _isComposing || _game is null)
            return;

        _isProcessingMove = true;
        _swapCountsAsMove = countsAsPlayerSwap;
        _words.Clear(); // last-combo semantics: the new move's words replace the old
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
        _words.Add(new WordEntry(word, wave));
        _roundWordCount++;
        if (word.Length > _roundLongestWord.Length)
            _roundLongestWord = word;
        UpdateRoundStats();
    }

    private void OnWaveChanged(int wave)
    {
        // Wave 0 is the move's first match — no combo yet; wave 1+ deserves the "×N" flash.
        if (wave > 0)
            _comboText.Text = $"×{wave + 1}";
    }

    private void OnMoveCompleted(MoveResult result)
    {
        // Only a successful player swap is a "move" — a shuffle's log is always
        // successful but is not the player's doing, and a failed swap never counts.
        if (result.Success && _swapCountsAsMove)
        {
            _moveCount++;
            _movesText.Text = _moveCount.ToString();
        }

        // ComboDepth counts waves beyond the first, so a depth of 1 means two waves → ×2.
        if (result.ComboDepth > 0)
            _roundBestCombo = Math.Max(_roundBestCombo, result.ComboDepth + 1);
        UpdateRoundStats();
        UpdateStatusBar(result.Score, result.ComboDepth);
        UpdateHighScore(result.Score);
        // The engine board is final by now (stateless per move), so this is the cheap,
        // safe moment to detect a dead board and persist the round summary.
        UpdateNoMovesHint();
        PersistUiState();
    }

    /// <summary>
    /// Shows or hides the "no moves" hint per <see cref="GameEngine.HasAnyValidSwap"/>,
    /// and gives a dead board its moment: the round-over banner with the closing
    /// summary, once per dead episode (see <see cref="_roundOverShown"/>). A live board
    /// re-arms the latch, and the wholesale re-render of a round reset sweeps the
    /// banner — the "dismissed by restart/shuffle" contract.
    /// </summary>
    private void UpdateNoMovesHint()
    {
        if (_game is null)
            return;

        if (Engine.HasAnyValidSwap())
        {
            _noMovesHint.IsVisible = false;
            _roundOverShown = false; // a live board may die again later — that earns a new banner
            return;
        }

        _noMovesHint.IsVisible = true;
        _noMovesHint.Text = "No moves left — round over. Shuffle or New!";
        if (_roundOverShown)
            return;

        _roundOverShown = true;
        _boardView.ShowRoundOverBanner("No moves left — round over.", RoundSummary());
    }

    /// <summary>Refreshes the stats block from the per-round fields.</summary>
    private void UpdateRoundStats()
    {
        var combo = _roundBestCombo > 0 ? $"×{_roundBestCombo}" : "—";
        var longest = _roundLongestWord.Length > 0
            ? $"{_roundLongestWord.ToUpperInvariant()} ({_roundLongestWord.Length})"
            : "—";
        _roundStatsBlock.Text = $"Words {_roundWordCount} · Moves {_moveCount} · Best combo {combo} · Longest {longest}";
    }

    /// <summary>The dead-board banner's closing line: the round's headline records.</summary>
    private string RoundSummary()
    {
        var combo = _roundBestCombo > 0 ? $"×{_roundBestCombo}" : "—";
        var longest = _roundLongestWord.Length > 0 ? _roundLongestWord.ToUpperInvariant() : "—";
        return $"Score {Engine.Score} · best combo {combo} · longest {longest}";
    }

    /// <summary>
    /// The write-through: a finished move whose score exceeds the stored best becomes
    /// the new entry — the score outright, the combo/longest-word bests as the merged
    /// maxima — persisted (exactly one write per record-breaking move), reflected in
    /// the status line's Best, and celebrated with the one-time golden banner.
    /// </summary>
    private void UpdateHighScore(int score)
    {
        if (score <= _best.HighScore)
            return;

        _best = new MobileHighScoreEntry(
            score,
            Math.Max(_best.BestCombo, _roundBestCombo),
            _roundLongestWord.Length > _best.LongestWord.Length ? _roundLongestWord : _best.LongestWord);
        MobileScoreStore.Save(_best);
        _bestText.Text = _best.HighScore.ToString();
        _boardView.ShowNewBestBanner();
    }

    /// <summary>Refreshes the combo indicator and starts the score count-up.</summary>
    private void UpdateStatusBar(int score, int comboDepth)
    {
        // ComboDepth counts waves beyond the first, so 1 means two waves → ×2.
        _comboText.Text = comboDepth > 0 ? $"×{comboDepth + 1}" : "—";
        StartScoreCountUp(score);
    }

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
    /// session's words/moves/combo/longest show on the stats block until the first
    /// move of the new round replaces them (the board itself starts fresh — see
    /// <see cref="MobileUiStateStore"/> for why).
    /// </summary>
    private void RestoreUiState()
    {
        var state = MobileUiStateStore.Load();
        if (state.Words == 0 && state.Moves == 0 && state.BestCombo == 0 && state.LongestWord.Length == 0)
            return;

        _roundWordCount = state.Words;
        _moveCount = state.Moves;
        _roundBestCombo = state.BestCombo;
        _roundLongestWord = state.LongestWord;
        _movesText.Text = _moveCount.ToString();
        UpdateRoundStats();
    }

    /// <summary>Persists the current round summary (the thin mobile ui-state).</summary>
    private void PersistUiState() =>
        MobileUiStateStore.Save(new MobileUiState(
            _roundWordCount, _moveCount, _roundBestCombo, _roundLongestWord, DateTime.UtcNow));

    /// <summary>Surfaces a compose/persist failure without crashing; the running game is untouched.</summary>
    private async Task ShowGameErrorAsync(Exception ex, string action) =>
        await DisplayAlert(
            "TIARA — configuration error",
            $"{ex.Message}\n\nThe current game keeps running; {action} was cancelled.",
            "OK");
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

    /// <summary>The badge ink: golden on combo waves, muted otherwise.</summary>
    public Color BadgeColor => IsCombo ? Color.FromArgb("#FFD966") : Color.FromArgb("#FF9E9786");

    /// <summary>The word for the bold column, upper-case.</summary>
    public string WordText => Word.ToUpperInvariant();

    /// <summary>The score-contribution column, e.g. "+12".</summary>
    public string ScoreText => $"+{Score}";
}
