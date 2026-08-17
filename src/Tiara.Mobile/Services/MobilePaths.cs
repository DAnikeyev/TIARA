namespace Tiara.Mobile.Services;

/// <summary>
/// Where the mobile app keeps its files (Step 20): everything lives under MAUI's
/// per-app data directory, mirroring the WPF app's <c>%AppData%/Tiara</c> layout —
/// <c>config.json</c> (user settings), <c>highscore.json</c> (best score),
/// <c>uistate.json</c> (round summary) and <c>data/</c> (the bundled word lists plus
/// <c>gameconfig.default.json</c>, copied there on first run). Paths in
/// <see cref="Tiara.Core.GameConfig.WordListPath"/> (<c>data/words-game.txt</c>) are
/// relative to the app data root, so Core resolves them unchanged.
/// </summary>
public static class MobilePaths
{
    /// <summary>The bundled data files, copied from the APK assets on first run.</summary>
    public static string DataDir { get; } = Path.Combine(FileSystem.AppDataDirectory, "data");

    /// <summary>The shipped default config (copied next to the word lists).</summary>
    public static string DefaultConfigPath { get; } = Path.Combine(DataDir, "gameconfig.default.json");

    /// <summary>The user's config override, written by the Settings page.</summary>
    public static string UserConfigPath { get; } = Path.Combine(FileSystem.AppDataDirectory, "config.json");

    /// <summary>The all-time best score file.</summary>
    public static string HighScorePath { get; } = Path.Combine(FileSystem.AppDataDirectory, "highscore.json");

    /// <summary>The persisted round summary (the thin mobile ui-state).</summary>
    public static string UiStatePath { get; } = Path.Combine(FileSystem.AppDataDirectory, "uistate.json");

    /// <summary>
    /// Resolves a configured path against the app data root: absolute paths pass
    /// through, relative ones (<c>data/words-game.txt</c>) land inside the app data
    /// directory where the bootstrap put the bundled files.
    /// </summary>
    public static string ResolveInAppData(string configuredPath) =>
        Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.Combine(FileSystem.AppDataDirectory, configuredPath);
}
