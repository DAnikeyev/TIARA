using System.Windows;

namespace Tiara.App;

/// <summary>
/// The Step 13 startup splash: a minimal, non-interactive note ("TIARA — loading
/// dictionary…") shown by <see cref="App"/> while <see cref="GameSetup.Compose"/>
/// runs on a background thread. It only appears when the composition is slow (see
/// <see cref="App.LoaderDelayMs"/>) — fast dictionary loads never flash it — and
/// closes as soon as <see cref="MainWindow"/> is on screen.
/// </summary>
public partial class LoadingWindow : Window
{
    public LoadingWindow()
    {
        InitializeComponent();
    }
}
