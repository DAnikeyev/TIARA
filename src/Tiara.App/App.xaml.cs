using System.IO;
using System.Windows;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// Composition root: loads the effective config (shipped defaults + %AppData%
/// override via <see cref="AppConfigLoader"/>) and composes the whole game —
/// dictionary trie, word finder and <see cref="GameEngine"/> — through
/// <see cref="GameSetup"/>, then shows the main window on the rendered board.
/// Any configuration problem (invalid values, missing word list, unreadable file)
/// becomes a MessageBox, never a crash.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        GameComposition game;
        try
        {
            game = GameSetup.Compose(AppConfigLoader.LoadEffective());
        }
        catch (Exception ex) when (ex is ConfigException or IOException) // IOException covers FileNotFound/DirectoryNotFound
        {
            MessageBox.Show(
                $"{ex.Message}\n\nThe game cannot start. Delete or fix the file mentioned above and try again.",
                "TIARA — configuration error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
            return;
        }

        var window = new MainWindow(game);
        MainWindow = window;
        window.Show();
    }
}
