using System.IO;
using System.Windows;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// Composition root: loads the effective config (shipped defaults + %AppData%
/// override via <see cref="AppConfigLoader"/>), builds the dictionary trie and the
/// <see cref="GameEngine"/>, then shows the main window on the rendered board.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        GameEngine engine;
        try
        {
            var config = AppConfigLoader.LoadEffective();
            var dictionary = new DictionaryService(AppConfigLoader.ResolveWordListPath(config));
            var rng = config.Seed is int seed ? new StandardRandom(seed) : new StandardRandom();
            engine = new GameEngine(config, new WordFinder(dictionary.Trie), rng);
        }
        catch (Exception ex) when (ex is ConfigException or FileNotFoundException)
        {
            MessageBox.Show(
                $"{ex.Message}\n\nThe game cannot start. Delete or fix the file mentioned above and try again.",
                "TIARA — configuration error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
            return;
        }

        var window = new MainWindow(engine);
        MainWindow = window;
        window.Show();
    }
}
