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
/// <remarks>
/// Since Step 13 the startup composition is asynchronous: <see cref="OnStartup"/>
/// returns immediately after kicking off <see cref="StartupAsync"/>, which runs
/// <see cref="GameSetup.Compose"/> on a background thread (<c>Task.Run</c> — the
/// trie/engine are pure BCL with no UI affinity) so a 370k-word
/// <c>words-full.txt</c> load never freezes the dispatcher. Everything after the
/// await — <see cref="LoadingWindow"/>, <see cref="MainWindow"/>, the error
/// MessageBox — happens on the UI thread (no <c>ConfigureAwait(false)</c> here);
/// a startup failure keeps the exact synchronous-era behavior: one MessageBox,
/// then <see cref="Application.Shutdown"/> with exit code -1.
/// </remarks>
public partial class App : Application
{
    /// <summary>
    /// How long the startup composition gets to finish before the
    /// <see cref="LoadingWindow"/> appears. The default dictionary
    /// (<c>words-10k.txt</c>) composes well inside this budget, so the splash
    /// never flashes on a normal launch; the big list takes seconds and shows it.
    /// Chosen over an unconditional splash exactly to avoid that flash — the
    /// error path stays simple: the splash may or may not be open when a
    /// compose fails, and <see langword="null"/>-closing covers both cases.
    /// </summary>
    public const int LoaderDelayMs = 200;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        GameConfig config;
        try
        {
            config = AppConfigLoader.LoadEffective();
        }
        catch (Exception ex) when (ex is ConfigException or IOException) // IOException covers FileNotFound/DirectoryNotFound
        {
            FailStartup(ex);
            return;
        }

        // async void: an unexpected exception escapes to the dispatcher exactly
        // like the old synchronous startup would crash; expected ones are
        // handled inside StartupAsync.
        await StartupAsync(config);
    }

    /// <summary>
    /// The async startup sequence for an already-loaded config (public so the
    /// Step 13 headless harness drives the real path with a chosen word list).
    /// Composes on a background thread; if that outlives
    /// <see cref="LoaderDelayMs"/>, shows the <see cref="LoadingWindow"/> —
    /// never otherwise, so fast loads don't flash. Back on the UI thread,
    /// constructs and shows <see cref="MainWindow"/>, then closes the splash
    /// (main window first — with <c>OnLastWindowClose</c>, closing the only
    /// open window earlier would shut the app down mid-startup). Expected
    /// failures (<see cref="ConfigException"/>, <see cref="IOException"/>)
    /// surface the startup MessageBox and shut down — the composition task is
    /// awaited exactly once, so its exception is never observed twice or lost.
    /// </summary>
    public async Task StartupAsync(GameConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var composing = Task.Run(() => GameSetup.Compose(config));
        LoadingWindow? loader = null;
        GameComposition game;
        try
        {
            // WhenAny: the loser (delay or compose) simply elapses unobserved —
            // the compose task itself is always awaited below, exactly once.
            var firstDone = await Task.WhenAny(composing, Task.Delay(LoaderDelayMs));
            if (firstDone != composing)
            {
                loader = new LoadingWindow();
                loader.Show();
            }

            game = await composing; // resumes on the UI thread
        }
        catch (Exception ex) when (ex is ConfigException or IOException)
        {
            loader?.Close();
            FailStartup(ex);
            return;
        }

        var window = new MainWindow(game);
        MainWindow = window;
        window.Show();
        loader?.Close();
    }

    /// <summary>The startup failure path, unchanged from the synchronous era:
    /// one MessageBox explaining the problem, then exit code -1.</summary>
    private void FailStartup(Exception ex)
    {
        MessageBox.Show(
            $"{ex.Message}\n\nThe game cannot start. Delete or fix the file mentioned above and try again.",
            "TIARA — configuration error", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(-1);
    }
}
