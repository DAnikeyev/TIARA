namespace Tiara.Mobile.Game;

/// <summary>
/// The How-to-Play page: the MAUI twin of the WPF How to Play window — the trail-mode
/// rules in plain text with the currently configured minimum word length interpolated,
/// including the LUCK slider and the bottom-row boost (Step 26). Read-only; the
/// navigation bar's Back pops it.
/// </summary>
public sealed class HowToPlayPage : ContentPage
{
    private static readonly Color PageBackground = Color.FromArgb("#FF1B1F27");

    /// <summary>Opens the page; <paramref name="minWordLength"/> comes from the live config.</summary>
    public HowToPlayPage(int minWordLength)
    {
        Title = "How to Play";
        BackgroundColor = PageBackground;

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14, 10, 14, 20),
                Children =
                {
                    new Label
                    {
                        Text =
                            "Press on a tile and DRAG through neighbouring tiles (sideways and " +
                            "diagonally) to trace a word, then release to submit.\n\n" +
                            $"A trail counts when it spells a dictionary word of at least {minWordLength} letters " +
                            "and stays within the bend rule — Settings picks between one bend (classic L-shaped " +
                            "words) and unlimited bends (free-form snake trails). An invalid trail flashes red " +
                            "and nothing is lost.\n\n" +
                            "A valid word clears: its tiles disappear, everything above falls down, and fresh " +
                            "letters drop in from the top. There are no automatic chain reactions — words lying " +
                            "on the board are part of the puzzle for YOU to find.\n\n" +
                            "The LUCK slider steers those falling letters: at 0 they are honest random draws, " +
                            "at 1 the game quietly biases refills towards long, findable words. It works live — " +
                            "drag it mid-game. The Boost toggle separately controls the once-per-move mutation: " +
                            "with it on, one bottom-row tile rerolls to a letter chosen to build good words; " +
                            "with it off, no tile ever changes.\n\n" +
                            "Settings can also disable diagonal steps (horizontal/vertical trails only) and tune " +
                            "the board size, alphabet, luck, mutation rule and dictionary.",
                        TextColor = Colors.White,
                        FontSize = 14,
                    },
                },
            },
        };
    }
}
