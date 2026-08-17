using System.Windows;

namespace Tiara.App;

/// <summary>
/// The Help menu's rules dialog (Step 09): the game rules in plain text, with the
/// currently configured minimum word length interpolated. Read-only — OK (or Enter,
/// or Esc, via <c>IsDefault</c>/<c>IsCancel</c>) simply closes it.
/// </summary>
public partial class HowToPlayWindow : Window
{
    /// <summary>Opens the dialog; <paramref name="minWordLength"/> comes from the live config.</summary>
    public HowToPlayWindow(int minWordLength)
    {
        InitializeComponent();

        RulesText.Text =
            "Swap two orthogonally adjacent tiles — click one, then a neighbour, or simply drag.\n\n" +
            $"A swap that completes a dictionary word of at least {minWordLength} letters along a " +
            "straight or one-bend path through the two swapped tiles clears those tiles and scores; " +
            "a swap that forms no word simply slides back.\n\n" +
            "Cleared tiles fall down and new ones drop in from above. Words that the fall completes " +
            "clear as well — every extra chain wave multiplies that wave's score (×2, ×3, …). " +
            "Chains are capped at 10 combo waves.\n\n" +
            "After every wave, one tile whose letter appears more than twice on the board mutates " +
            "to a new letter — boards keep evolving.\n\n" +
            "Several rules are toggleable in Settings: chain reactions (combos) can be switched off " +
            "for single-wave moves, word paths can be restricted to straight lines only " +
            "(no L-shaped bends), and diagonal lines can be disabled entirely " +
            "(horizontal/vertical words only).\n\n" +
            "Shortcuts: R deals a new board, S shuffles the letters. While a move is animating, " +
            "a click anywhere skips to its end.";
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
