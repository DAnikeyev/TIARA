using Tiara.Core;

namespace Tiara.Mobile.Game;

/// <summary>
/// The Settings page (Step 20; trail-mode fields since the <c>word-trail</c> branch):
/// edits every <see cref="GameConfig"/> field the desktop Settings window offers —
/// board size, weighted alphabet, minimum word length, word list (the three bundled
/// choices), seed, board-generation retries, the trail rules (bend limit, diagonal
/// steps), the smart-drop pair (starting luck, aging mutation — Step 26) and the four
/// animation durations. Apply builds a config, runs it through
/// <see cref="GameConfig.Validate"/> (parse failures and rule violations both surface
/// as a red error line and block the apply), then hands it to the game page's apply
/// callback — which persists it and starts a fresh round — and pops back.
/// </summary>
public sealed class SettingsPage : ContentPage
{
    private static readonly Color PageBackground = Color.FromArgb("#FF1B1F27");

    /// <summary>The bundled word lists the picker offers (label → config path).</summary>
    private static readonly (string Label, string Path)[] WordLists =
    {
        ("Game list (~72k words, default)", "data/words-game.txt"),
        ("Legacy top-10k", "data/words-10k.txt"),
        ("Full English list (incl. names)", "data/words-full.txt"),
    };

    /// <summary>The bend-rule choices: the limit and its label (null = unlimited).</summary>
    private static readonly (int? MaxBends, string Label)[] BendChoices =
    {
        (1, "One bend (L-shaped words)"),
        (null, "Unlimited (free-form trails)"),
    };

    /// <summary>The aging-mutation choices: the mode and its label.</summary>
    private static readonly (MutationMode Mode, string Label)[] MutationChoices =
    {
        (MutationMode.SmartBottomRow, "Smart bottom-row reroll"),
        (MutationMode.Random, "Random (classic aging)"),
        (MutationMode.None, "None"),
    };

    private readonly Func<GameConfig, Task> _apply;
    private readonly GameConfig _current;

    private readonly Entry _boardSize;
    private readonly Entry _letters;
    private readonly Entry _minWordLength;
    private readonly Picker _wordList;
    private readonly Entry _seed;
    private readonly Entry _spawnAttempts;
    private readonly Picker _maxBends;
    private readonly CheckBox _allowDiagonals;
    private readonly Entry _luck;
    private readonly Picker _mutationMode;
    private readonly Entry _swapMs;
    private readonly Entry _removeMs;
    private readonly Entry _fallMs;
    private readonly Entry _spawnMs;
    private readonly Label _error;
    private readonly Button _applyButton;
    private readonly Button _cancelButton;

    private string _wordListPath; // the path the picker last resolved to

    public SettingsPage(GameConfig current, Func<GameConfig, Task> apply)
    {
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        _wordListPath = current.WordListPath;

        Title = "Settings";
        BackgroundColor = PageBackground;

        var selectedIndex = Array.FindIndex(WordLists, wl => wl.Path == current.WordListPath);
        var choices = WordLists.Select(wl => wl.Label).ToList();
        if (selectedIndex < 0)
        {
            // A custom word list (pushed to the app data dir by hand): keep it selectable.
            choices.Add($"Custom: {current.WordListPath}");
            selectedIndex = choices.Count - 1;
        }

        _boardSize = Numeric(current.BoardSize.ToString());
        _letters = new Entry { Text = current.Letters, TextColor = Colors.White };
        _minWordLength = Numeric(current.MinWordLength.ToString());
        _wordList = new Picker { SelectedIndex = selectedIndex, Title = "Word list", TextColor = Colors.White };
        _wordList.ItemsSource = choices;
        _wordList.SelectedIndexChanged += (_, _) =>
        {
            var idx = _wordList.SelectedIndex;
            _wordListPath = idx >= 0 && idx < WordLists.Length ? WordLists[idx].Path : _current.WordListPath;
        };
        _seed = new Entry
        {
            Text = current.Seed?.ToString() ?? string.Empty,
            Placeholder = "empty = a new random board each round",
            Keyboard = Keyboard.Numeric,
            TextColor = Colors.White,
        };
        _spawnAttempts = Numeric(current.SpawnAttempts.ToString());
        _maxBends = new Picker
        {
            Title = "Path bends",
            TextColor = Colors.White,
            ItemsSource = BendChoices.Select(b => b.Label).ToList(),
            SelectedIndex = current.MaxBends is 1 ? 0 : 1,
        };
        _allowDiagonals = new CheckBox
        {
            IsChecked = current.AllowDiagonals,
            HorizontalOptions = LayoutOptions.Start,
            BackgroundColor = Color.FromArgb("#FF3A4150"),
        };
        _luck = new Entry
        {
            Text = current.Luck.ToString("0.##"),
            Placeholder = "0 = honest random, 1 = maximal bias",
            Keyboard = Keyboard.Numeric,
            TextColor = Colors.White,
        };
        _mutationMode = new Picker
        {
            Title = "Aging mutation",
            TextColor = Colors.White,
            ItemsSource = MutationChoices.Select(m => m.Label).ToList(),
            SelectedIndex = current.MutationMode switch
            {
                MutationMode.Random => 1,
                MutationMode.None => 2,
                _ => 0,
            },
        };
        _swapMs = Numeric(current.AnimationMs.Swap.ToString());
        _removeMs = Numeric(current.AnimationMs.Remove.ToString());
        _fallMs = Numeric(current.AnimationMs.Fall.ToString());
        _spawnMs = Numeric(current.AnimationMs.Spawn.ToString());
        _error = new Label
        {
            Text = string.Empty,
            TextColor = Color.FromArgb("#F85149"),
            FontSize = 13,
            IsVisible = false,
        };

        _applyButton = new Button
        {
            Text = "Apply (new round)",
            FontSize = 14,
            TextColor = Colors.White,
            BackgroundColor = Color.FromArgb("#FF3A4150"),
            Padding = new Thickness(12, 8),
        };
        _applyButton.Clicked += (_, _) => _ = OnApplyClicked();

        _cancelButton = new Button
        {
            Text = "Cancel",
            FontSize = 14,
            TextColor = Colors.White,
            BackgroundColor = Color.FromArgb("#FF3A4150"),
            Padding = new Thickness(12, 8),
        };
        _cancelButton.Clicked += (_, _) => _ = Navigation.PopAsync();

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14, 10),
                Spacing = 10,
                Children =
                {
                    Row("Board size (3–20)", _boardSize),
                    Row("Letters (weighted A–Z)", _letters),
                    Row("Min word length (3–N×2)", _minWordLength),
                    Row("Word list", _wordList),
                    Row("Seed (empty = random)", _seed),
                    Row("Board retries (spawnAttempts)", _spawnAttempts),
                    Row("Path bends", _maxBends),
                    Row("Allow diagonal steps", _allowDiagonals),
                    Row("Luck 0–1 (starting smart-drop luck)", _luck),
                    Row("Aging mutation", _mutationMode),
                    Row("Swap animation, ms", _swapMs),
                    Row("Remove animation, ms", _removeMs),
                    Row("Fall animation, ms", _fallMs),
                    Row("Spawn animation, ms", _spawnMs),
                    _error,
                    new HorizontalStackLayout
                    {
                        Spacing = 10,
                        Margin = new Thickness(0, 8, 0, 20),
                        Children = { _applyButton, _cancelButton },
                    },
                },
            },
        };
    }

    /// <summary>Parses the entered values into a config, or null (with the error line set).</summary>
    private GameConfig? TryBuildConfig()
    {
        var boardSize = ParseInt("Board size", _boardSize.Text);
        var minWordLength = ParseInt("Min word length", _minWordLength.Text);
        var spawnAttempts = ParseInt("Board retries", _spawnAttempts.Text);
        var swap = ParseInt("Swap animation", _swapMs.Text);
        var remove = ParseInt("Remove animation", _removeMs.Text);
        var fall = ParseInt("Fall animation", _fallMs.Text);
        var spawn = ParseInt("Spawn animation", _spawnMs.Text);
        if (boardSize is null || minWordLength is null || spawnAttempts is null
            || swap is null || remove is null || fall is null || spawn is null)
        {
            return null;
        }

        int? seed = null;
        var seedText = (_seed.Text ?? string.Empty).Trim();
        if (seedText.Length > 0)
        {
            seed = ParseInt("Seed", seedText);
            if (seed is null)
                return null;
        }

        var luckText = (_luck.Text ?? "0.5").Trim();
        if (!double.TryParse(luckText, System.Globalization.CultureInfo.InvariantCulture, out var luck))
        {
            ShowError($"Luck: '{luckText}' is not a number.");
            return null;
        }

        var config = new GameConfig
        {
            BoardSize = boardSize.Value,
            Letters = (_letters.Text ?? string.Empty).Trim().ToUpperInvariant(),
            MinWordLength = minWordLength.Value,
            WordListPath = _wordListPath,
            Seed = seed,
            SpawnAttempts = spawnAttempts.Value,
            MaxBends = BendChoices[Math.Clamp(_maxBends.SelectedIndex, 0, BendChoices.Length - 1)].MaxBends,
            AllowDiagonals = _allowDiagonals.IsChecked,
            Luck = luck,
            MutationMode = MutationChoices[Math.Clamp(_mutationMode.SelectedIndex, 0, MutationChoices.Length - 1)].Mode,
            AnimationMs = new AnimationTimings
            {
                Swap = swap.Value,
                Remove = remove.Value,
                Fall = fall.Value,
                Spawn = spawn.Value,
            },
        };

        try
        {
            config.Validate();
        }
        catch (ConfigException ex)
        {
            ShowError(ex.Message);
            return null;
        }

        return config;
    }

    private async Task OnApplyClicked()
    {
        if (TryBuildConfig() is not { } config)
            return; // the error line explains what to fix

        _applyButton.IsEnabled = false;
        _cancelButton.IsEnabled = false;
        try
        {
            await _apply(config); // composes + persists; the game page shows its overlay
            await Navigation.PopAsync();
        }
        finally
        {
            _applyButton.IsEnabled = true;
            _cancelButton.IsEnabled = true;
        }
    }

    private int? ParseInt(string caption, string? text)
    {
        if (int.TryParse((text ?? string.Empty).Trim(), out var value))
            return value;

        ShowError($"{caption}: '{text}' is not a whole number.");
        return null;
    }

    private void ShowError(string message)
    {
        _error.Text = message;
        _error.IsVisible = true;
    }

    private static Entry Numeric(string text) => new()
    {
        Text = text,
        Keyboard = Keyboard.Numeric,
        TextColor = Colors.White,
    };

    private static IView Row(string caption, View input) =>
        new VerticalStackLayout
        {
            Spacing = 3,
            Children =
            {
                new Label { Text = caption, FontSize = 12, TextColor = Color.FromArgb("#FF9E9786") },
                input,
            },
        };
}
