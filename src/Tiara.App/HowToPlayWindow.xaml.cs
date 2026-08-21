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
            "There is no swapping in this mode: press on a tile and DRAG through neighbouring " +
            "tiles (sideways and diagonally) to trace a word, then release to submit. Traced tiles " +
            "light up as you go; moving back onto the previous tile takes it back off the trail.\n\n" +
            $"A trail counts when it spells a dictionary word of at least {minWordLength} letters " +
            "and stays within the bend rule — Settings picks between one bend (classic L-shaped " +
            "words) and unlimited bends (free-form snake trails). An invalid trail flashes red " +
            "and nothing is lost.\n\n" +
            "A valid word clears: its tiles disappear, everything above falls down, and fresh " +
            "letters drop in from the top. There are no automatic chain reactions — words lying " +
            "on the board are part of the puzzle for YOU to find.\n\n" +
            "After every cleared word, one tile may change its letter — with the Bottom-row " +
            "boost on, a bottom-row tile rerolls to a letter chosen to build good words.\n\n" +
            "The LUCK slider (top of the window) steers the falling letters: at 0 they are " +
            "honest random draws, at 1 the game quietly biases refills towards long, findable " +
            "words. It works live — drag it mid-game.\n\n" +
            "Settings can also disable diagonal steps (horizontal/vertical trails only) and tune " +
            "the board size, alphabet, luck, mutation rule and dictionary.\n\n" +
            "Shortcuts: R deals a new board, S shuffles the letters, H flashes a hint word. " +
            "While a move is animating, a tap anywhere skips to its end.";
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
