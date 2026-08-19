using System.IO;
using System.Windows;
using System.Windows.Threading;
using NLog;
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
/// <remarks>
/// Step 16 adds crash/error logging (NLog). The <c>nlog.config</c> shipped next
/// to the exe is loaded once per process (static constructor — a broken log
/// configuration must never keep the game from starting), and three global hooks
/// funnel the unexpected into <c>%AppData%/Tiara/logs/tiara.log</c>:
/// <see cref="DispatcherUnhandledException"/> (survivable UI-thread errors get a
/// MessageBox and the game keeps running; startup/teardown errors are flushed
/// and then crash exactly as before), <see cref="AppDomain.UnhandledException"/>
/// (log fatal, flush, let the process die) and
/// <see cref="TaskScheduler.UnobservedTaskException"/> (log warn, mark observed).
/// Every flush on a shutdown path goes through <see cref="FlushLogs"/>, which
/// never throws — log writes must not become the crash.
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

    /// <summary>
    /// How many UI-thread exceptions per session are survived via the MessageBox
    /// path before the app gives up: a window that throws on (nearly) every
    /// dispatcher pass is broken, and after this many there is nothing left to
    /// preserve — log, flush and crash.
    /// </summary>
    private const int MaxSurvivedDispatchErrors = 5;

    private static readonly Logger Log = LogManager.GetCurrentClassLogger();

    /// <summary>UI-thread exceptions survived so far (the storm guard).</summary>
    private int _survivedDispatchErrors;

    /// <summary>
    /// Loads <c>nlog.config</c> from the app directory exactly once per process,
    /// before any logging call. The optional flag makes a missing file a silent
    /// no-op (the app then runs unlogged); anything the loader throws is equally
    /// swallowed — logging must never take the game down.
    /// </summary>
    static App()
    {
        try
        {
            LogManager.Setup().LoadConfigurationFromFile(
                Path.Combine(AppContext.BaseDirectory, "nlog.config"));
        }
        catch (Exception)
        {
            // Unloggable by definition; the game still starts.
        }
    }

    /// <summary>
    /// Wires the three global exception hooks (Step 16) at the earliest possible
    /// moment, so they are live for the whole startup sequence — the harness and
    /// the generated <c>Main</c> both get them just by constructing the app.
    /// </summary>
    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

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
    /// Step 16 adds the startup log entries here (rather than in
    /// <see cref="OnStartup"/>) so they record every real composition, whatever
    /// launched it.
    /// </summary>
    public async Task StartupAsync(GameConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        LogStartupDetails(config);

        var composing = Task.Run(() => GameSetup.ComposeTrail(config));
        LoadingWindow? loader = null;
        TrailGameComposition game;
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

        Log.Info("game composed: {0:N0} words from '{1}' (board {2}x{2})",
            game.WordCount, SafeDictionaryPath(config), config.BoardSize);

        var window = new MainWindow(game);
        MainWindow = window;
        window.Show();
        loader?.Close();
    }

    /// <summary>
    /// The startup log lines (Step 16): app version, runtime, the config file in
    /// effect (the user override when present, otherwise the shipped defaults)
    /// and the seed — everything a bug report needs to reproduce the session.
    /// Reading the paths cannot throw meaningfully (File.Exists never throws for
    /// normal paths), and a logging failure must never stop the startup.
    /// </summary>
    private void LogStartupDetails(GameConfig config)
    {
        try
        {
            var configPath = File.Exists(AppConfigLoader.UserConfigPath)
                ? AppConfigLoader.UserConfigPath
                : AppConfigLoader.DefaultConfigPath;
            Log.Info("TIARA v{0} starting on {1} ({2})",
                typeof(App).Assembly.GetName().Version,
                System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
            Log.Info("config: '{0}'; seed: {1}", configPath, config.Seed?.ToString() ?? "(random)");
        }
        catch (Exception)
        {
            // Logging is best-effort on the happy path too.
        }
    }

    /// <summary>
    /// The dictionary path for the startup log, resolved the same way the
    /// composition resolved it; the configured path is the fallback when the
    /// file vanished in between (mirrors <see cref="MainWindow"/>'s
    /// DictionaryPathInUse — nothing here may throw over a log line).
    /// </summary>
    private static string SafeDictionaryPath(GameConfig config)
    {
        try
        {
            return AppConfigLoader.ResolveWordListPath(config);
        }
        catch (ConfigException)
        {
            return config.WordListPath;
        }
    }

    /// <summary>The startup failure path, unchanged from the synchronous era:
    /// one MessageBox explaining the problem, then exit code -1 (Step 16 adds
    /// the Error entry before the dialog — the dialog itself is byte-for-byte
    /// what it was).</summary>
    private void FailStartup(Exception ex)
    {
        Log.Error(ex, "startup failed — the game cannot start");
        MessageBox.Show(
            $"{ex.Message}\n\nThe game cannot start. Delete or fix the file mentioned above and try again.",
            "TIARA — configuration error", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(-1);
    }

    /// <summary>
    /// <see cref="Application.DispatcherUnhandledException"/> (Step 16): an
    /// unexpected exception escaped a dispatcher operation. With a live main
    /// window it is survivable — log it, show a MessageBox and keep playing
    /// (<see cref="DispatcherUnhandledExceptionEventArgs.Handled"/> stops the
    /// crash). Without one (startup, teardown, or the window broken by repeated
    /// failures — see <see cref="MaxSurvivedDispatchErrors"/>), nothing
    /// sensible can continue: log fatal, flush, and leave the event unhandled so
    /// the process dies exactly as it would have without logging.
    /// </summary>
    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            if (MainWindow is { IsLoaded: true } && _survivedDispatchErrors < MaxSurvivedDispatchErrors)
            {
                Log.Error(e.Exception, "unexpected UI-thread exception — the game keeps running");
                e.Handled = true; // set before the dialog: whatever it does, the app survives
                _survivedDispatchErrors++;
                MessageBox.Show(
                    $"{e.Exception.Message}\n\nThe game keeps running; if anything looks wrong, close and restart the game.",
                    "TIARA — unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            else
            {
                Log.Fatal(e.Exception, "unexpected UI-thread exception with no live window — the app will close");
                FlushLogs(); // e.Handled stays false: the dispatcher crash proceeds
            }
        }
        catch (Exception ex)
        {
            // The error handler itself must never become the crash.
            try
            {
                Log.Fatal(ex, "reporting an unhandled exception failed");
                FlushLogs();
            }
            catch (Exception)
            {
                // Nothing left to try.
            }
        }
    }

    /// <summary>
    /// <see cref="AppDomain.UnhandledException"/> (Step 16): the last log entry
    /// this process will ever write. Log fatal, flush, return — the CLR then
    /// terminates the process; observing it is not an option here.
    /// </summary>
    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        try
        {
            if (e.ExceptionObject is Exception ex)
                Log.Fatal(ex, "unhandled exception outside the UI thread — the process will exit");
            else
                Log.Fatal("unhandled non-CLR exception ({0}) — the process will exit", e.ExceptionObject);
            FlushLogs();
        }
        catch (Exception)
        {
            // The process is dying; logging about failing to log helps nobody.
        }
    }

    /// <summary>
    /// <see cref="TaskScheduler.UnobservedTaskException"/> (Step 16): a task
    /// exception nobody awaited (e.g. an abandoned fire-and-forget). Log it as a
    /// warning and mark it observed, so a cosmetic leak cannot kill the process
    /// on the finalizer thread.
    /// </summary>
    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        try
        {
            Log.Warn(e.Exception, "unobserved task exception (marked observed)");
            e.SetObserved();
        }
        catch (Exception)
        {
            // Never let the finalizer thread die over logging.
        }
    }

    /// <summary>Flushes NLog's targets on exit paths (Step 16). Never throws:
    /// a broken log target cannot be allowed to take the app with it.</summary>
    private static void FlushLogs()
    {
        try
        {
            LogManager.Flush(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // Nothing to do — the log is best-effort by contract.
        }
    }

    /// <summary>One last flush on the way out, whatever exit code awaits.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
        FlushLogs();
    }
}
