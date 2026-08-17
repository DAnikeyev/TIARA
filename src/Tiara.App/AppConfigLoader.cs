using System.IO;
using NLog;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// App-side config wiring around the UI-free <see cref="ConfigStore"/>: loads the
/// shipped <c>data/gameconfig.default.json</c> (copied to the output directory by the
/// csproj), then lets the user's <c>%AppData%/Tiara/config.json</c> override it, and
/// resolves the configured word-list path so the app finds it whether it was launched
/// from the repo root (<c>dotnet run</c>, cwd-relative path works) or from the built
/// exe (path is resolved against the output directory).
/// </summary>
/// <remarks>
/// Self-healing: neither layer may block startup. An unreadable file (corrupt JSON,
/// truncated by a crash, zero-filled) falls back to the next layer — a broken user
/// config is preserved as <c>config.json.broken</c> and logged, a broken shipped
/// default falls back to <see cref="GameConfig.Default"/>. Strict load errors remain
/// only where they mean something (the Settings flow validates user input).
/// </remarks>
public static class AppConfigLoader
{
    private static readonly Logger Log = LogManager.GetCurrentClassLogger();

    /// <summary>Directory of the per-user override file; created by the Settings window in Step 08.</summary>
    public static string UserConfigDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tiara");

    /// <summary>The per-user override file; when present it replaces the shipped defaults wholesale.</summary>
    public static string UserConfigPath { get; } = Path.Combine(UserConfigDirectory, "config.json");

    /// <summary>
    /// The dictionary that was the shipped default before Step 19 (<c>words-game.txt</c>
    /// replaced it). Configs pinned to exactly this path are treated as "not customized"
    /// so they pick up the new default instead of the tiny legacy list.
    /// </summary>
    public const string LegacyDefaultWordListPath = "data/words-10k.txt";

    /// <summary>
    /// The weighted alphabet that was the default before Step 24. Configs carrying
    /// exactly this string are treated as "not customized" and pick up the new
    /// flat-vowel default (a deliberately changed alphabet never matches).
    /// </summary>
    public const string LegacyDefaultLetters = "EEEEAAAIIOTNNSSRR";

    /// <summary>
    /// Loads the effective configuration: the shipped defaults, replaced by the user
    /// file when one exists and readable. Missing files are not errors (defaults
    /// apply). A user file that omits members gets <see cref="GameConfig.Default"/>
    /// values for them, which equal the shipped defaults.
    /// </summary>
    /// <remarks>
    /// Step 19 migration: a config whose <see cref="GameConfig.WordListPath"/> equals
    /// <see cref="LegacyDefaultWordListPath"/> exactly (the Step 04–18 shipped default,
    /// whether it came from an old default file or a user config saved back in that era)
    /// resolves to the new default — the user never chose that path, it chose them.
    /// Any other path (the legacy list re-selected deliberately, <c>words-full.txt</c>,
    /// a custom file) is respected as-is.
    /// </remarks>
    public static GameConfig LoadEffective()
    {
        var config = ConfigStore.TryLoad(DefaultConfigPath, out var shipped)
            ? Migrate(shipped!)
            : FallbackToDefaults(DefaultConfigPath);

        if (File.Exists(UserConfigPath))
        {
            if (ConfigStore.TryLoad(UserConfigPath, out var user))
                config = Migrate(user!);
            else
            {
                PreserveBrokenUserConfig();
                Log.Warn(
                    "User config '{0}' is unreadable — preserved as '{0}.broken', continuing with defaults.",
                    UserConfigPath);
            }
        }

        return config;
    }

    private static GameConfig FallbackToDefaults(string path)
    {
        Log.Warn("Shipped config '{0}' is unreadable — using built-in defaults.", path);
        return GameConfig.Default;
    }

    /// <summary>
    /// Keeps the corrupt file for inspection (overwrite an older .broken) and removes it
    /// from the config path so the next Settings save writes a fresh one. Best effort —
    /// a locked file just logs a second warning and stays put.
    /// </summary>
    private static void PreserveBrokenUserConfig()
    {
        try
        {
            File.Move(UserConfigPath, UserConfigPath + ".broken", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn(ex, "Could not preserve the broken user config as '{0}.broken'.", UserConfigPath);
        }
    }

    /// <summary>
    /// Rewrites the pre-Step-19 default word-list path and the pre-Step-24 default
    /// alphabet (both exact matches — the strings the shipped defaults wrote, never
    /// a deliberate user choice) to the current <see cref="GameConfig.Default"/>
    /// values; everything else passes through untouched.
    /// </summary>
    private static GameConfig Migrate(GameConfig config)
    {
        if (string.Equals(config.WordListPath, LegacyDefaultWordListPath, StringComparison.Ordinal))
            config = config with { WordListPath = GameConfig.Default.WordListPath };

        if (string.Equals(config.Letters, LegacyDefaultLetters, StringComparison.Ordinal))
            config = config with { Letters = GameConfig.Default.Letters };

        return config;
    }

    /// <summary>The shipped default config, next to the exe (data folder copied by the csproj).</summary>
    public static string DefaultConfigPath { get; } = Path.Combine(
        AppContext.BaseDirectory, "data", "gameconfig.default.json");

    /// <summary>
    /// Resolves <see cref="GameConfig.WordListPath"/> to an existing absolute file:
    /// first as configured (relative to the working directory), then against the
    /// output directory (where the csproj copies the data folder). Throws
    /// <see cref="ConfigException"/> when no candidate exists — the game is unplayable
    /// without a dictionary.
    /// </summary>
    public static string ResolveWordListPath(GameConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var candidates = new[]
        {
            config.WordListPath,
            Path.Combine(AppContext.BaseDirectory, config.WordListPath),
        };

        var existing = candidates.FirstOrDefault(File.Exists);
        if (existing is null)
            throw new ConfigException(
                $"Word list '{config.WordListPath}' not found (looked relative to the working " +
                $"directory and to '{AppContext.BaseDirectory}').");

        return Path.GetFullPath(existing);
    }
}
