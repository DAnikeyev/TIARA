using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// The settings dialog (Step 08): edits a draft copy of the live
/// <see cref="GameConfig"/> in plain text boxes, plus the two gameplay toggles
/// (Step 23) as checkboxes — combos and bent word paths. OK parses and validates
/// every field (field-level ranges here, then the full
/// <see cref="GameConfig.Validate"/> rule set) — on any failure an inline red
/// message appears and the dialog stays open; only a fully valid config is
/// exposed as <see cref="Result"/> and closes the dialog. Cancel discards
/// everything.
/// </summary>
public partial class SettingsWindow : Window
{
    /// <summary>Field-level caps beyond the model rules, so a typo cannot lock the UI for minutes.</summary>
    private const int MaxTimingMs = 60_000;
    private const int MaxSpawnAttempts = 10_000;

    /// <summary>Opens the dialog pre-filled with the config currently in play.</summary>
    public SettingsWindow(GameConfig current)
    {
        InitializeComponent();
        ArgumentNullException.ThrowIfNull(current);

        BoardSizeBox.Text = current.BoardSize.ToString();
        MinWordLengthBox.Text = current.MinWordLength.ToString();
        LettersBox.Text = current.Letters;
        WordListBox.Text = current.WordListPath;
        SeedBox.Text = current.Seed?.ToString() ?? string.Empty;
        SpawnAttemptsBox.Text = current.SpawnAttempts.ToString();
        BendsBox.ItemsSource = new[]
        {
            new BendsChoice(1, "One bend (L-shaped words)"),
            new BendsChoice(null, "Unlimited (free-form trails)"),
        };
        BendsBox.DisplayMemberPath = nameof(BendsChoice.Label);
        BendsBox.SelectedIndex = current.MaxBends is 1 ? 0 : 1;
        LuckBox.Text = current.Luck.ToString("0.##");
        MutationBox.ItemsSource = new[]
        {
            new MutationChoice(MutationMode.SmartBottomRow, "Smart bottom-row reroll"),
            new MutationChoice(MutationMode.Random, "Random (classic aging)"),
            new MutationChoice(MutationMode.None, "None"),
        };
        MutationBox.DisplayMemberPath = nameof(MutationChoice.Label);
        MutationBox.SelectedIndex = current.MutationMode switch
        {
            MutationMode.Random => 1,
            MutationMode.None => 2,
            _ => 0,
        };
        AllowDiagonalsBox.IsChecked = current.AllowDiagonals;
        SwapMsBox.Text = current.AnimationMs.Swap.ToString();
        RemoveMsBox.Text = current.AnimationMs.Remove.ToString();
        FallMsBox.Text = current.AnimationMs.Fall.ToString();
        SpawnMsBox.Text = current.AnimationMs.Spawn.ToString();
    }

    /// <summary>
    /// The validated config the user accepted; null while the dialog is open or when
    /// it was cancelled (callers apply only when ShowDialog returned true).
    /// </summary>
    public GameConfig? Result { get; private set; }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a word list",
            Filter = "Word lists (*.txt)|*.txt|All files (*.*)|*.*",
            CheckFileExists = true,
        };

        var configured = WordListBox.Text.Trim();
        if (!string.IsNullOrEmpty(configured))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(configured));
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                dialog.InitialDirectory = directory;
        }

        if (dialog.ShowDialog(this) == true)
            WordListBox.Text = dialog.FileName;
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (TryBuildConfig(out var config, out var error))
        {
            Result = config;
            DialogResult = true;
        }
        else
        {
            ErrorText.Text = error;
        }
    }

    /// <summary>
    /// Parses all fields (collecting the first problem into <paramref name="error"/>)
    /// and runs the model validation on the assembled config. Letters are trimmed and
    /// upper-cased exactly like <see cref="ConfigStore"/> normalizes on save.
    /// </summary>
    private bool TryBuildConfig(out GameConfig config, out string error)
    {
        config = null!;

        if (!TryParseIntInRange(BoardSizeBox, "Board size", 3, 20, out var boardSize, out error))
            return false;

        if (!TryParseIntInRange(MinWordLengthBox, "Min word length", 3, 10, out var minWordLength, out error))
            return false;

        var letters = LettersBox.Text.Trim().ToUpperInvariant();
        if (letters.Length == 0)
        {
            error = "Letters must not be empty.";
            return false;
        }

        var wordListPath = WordListBox.Text.Trim();
        if (wordListPath.Length == 0)
        {
            error = "Word list path must not be empty.";
            return false;
        }

        int? seed = null;
        var seedText = SeedBox.Text.Trim();
        if (seedText.Length > 0)
        {
            if (!int.TryParse(seedText, out var seedValue))
            {
                error = $"Seed must be a whole number or blank, but was '{seedText}'.";
                return false;
            }

            seed = seedValue;
        }

        if (!TryParseIntInRange(SpawnAttemptsBox, "Spawn attempts", 1, MaxSpawnAttempts, out var spawnAttempts, out error))
            return false;

        if (BendsBox.SelectedItem is not BendsChoice bends)
        {
            error = "Pick a path-bend rule.";
            return false;
        }

        var luckText = LuckBox.Text.Trim();
        if (!double.TryParse(luckText, System.Globalization.CultureInfo.InvariantCulture, out var luck)
            || luck < 0 || luck > 1)
        {
            error = $"Luck must be a number between 0 and 1, but was '{luckText}'.";
            return false;
        }

        if (MutationBox.SelectedItem is not MutationChoice mutation)
        {
            error = "Pick an aging-mutation rule.";
            return false;
        }

        if (!TryParseIntInRange(SwapMsBox, "Swap animation", 0, MaxTimingMs, out var swapMs, out error))
            return false;
        if (!TryParseIntInRange(RemoveMsBox, "Remove animation", 0, MaxTimingMs, out var removeMs, out error))
            return false;
        if (!TryParseIntInRange(FallMsBox, "Fall animation", 0, MaxTimingMs, out var fallMs, out error))
            return false;
        if (!TryParseIntInRange(SpawnMsBox, "Spawn animation", 0, MaxTimingMs, out var spawnMs, out error))
            return false;

        var candidate = new GameConfig
        {
            BoardSize = boardSize,
            Letters = letters,
            MinWordLength = minWordLength,
            WordListPath = wordListPath,
            Seed = seed,
            SpawnAttempts = spawnAttempts,
            MaxBends = bends.MaxBends,
            Luck = luck,
            MutationMode = mutation.Mode,
            AllowDiagonals = AllowDiagonalsBox.IsChecked == true,
            AnimationMs = new AnimationTimings { Swap = swapMs, Remove = removeMs, Fall = fallMs, Spawn = spawnMs },
        };

        try
        {
            candidate.Validate(); // full rule set incl. cross-field (e.g. minWordLength <= boardSize*2)
        }
        catch (ConfigException ex)
        {
            error = ex.Message;
            return false;
        }

        config = candidate;
        error = string.Empty;
        return true;
    }

    /// <summary>Parses one integer box with a range; the first violation wins.</summary>
    private static bool TryParseIntInRange(
        TextBox box, string label, int min, int max, out int value, out string error)
    {
        var text = box.Text.Trim();
        if (!int.TryParse(text, out value))
        {
            error = $"{label} must be a whole number, but was '{text}'.";
            return false;
        }

        if (value < min || value > max)
        {
            error = $"{label} must be between {min} and {max}, but was {value}.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

/// <summary>One entry of the path-bends selector: the bend limit (null = unlimited) and its label.</summary>
public sealed record BendsChoice(int? MaxBends, string Label);

/// <summary>One entry of the aging-mutation selector (Step 26).</summary>
public sealed record MutationChoice(MutationMode Mode, string Label);
