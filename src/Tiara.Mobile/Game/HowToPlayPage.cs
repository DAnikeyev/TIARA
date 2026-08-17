namespace Tiara.Mobile.Game;

/// <summary>
/// The How-to-Play page (Step 23): the MAUI twin of the WPF HowToPlayWindow —
/// the game rules in plain text with the currently configured minimum word
/// length interpolated, plus the note (added on both platforms in Step 23) that
/// combos and bent word paths are toggleable in Settings. Read-only; the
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
                            "Swap two orthogonally adjacent tiles — tap one, then a neighbour, or swipe.\n\n" +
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
                            "(horizontal/vertical words only).",
                        TextColor = Colors.White,
                        FontSize = 14,
                    },
                },
            },
        };
    }
}
