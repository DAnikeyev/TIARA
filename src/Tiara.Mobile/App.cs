using Tiara.Mobile.Game;

namespace Tiara.Mobile;

/// <summary>
/// The application (Step 20): hosts the single game page inside a NavigationPage so
/// Settings can be pushed/popped. The game page composes its engine asynchronously
/// and shows the board once ready (its own "composing" overlay covers the wait).
/// </summary>
public sealed class App : Application
{
    public App()
    {
        var nav = new NavigationPage(new GamePage())
        {
            BarBackground = new SolidColorBrush(Color.FromArgb("#FF262C37")),
            BarTextColor = Colors.White,
        };
        MainPage = nav;
    }
}
