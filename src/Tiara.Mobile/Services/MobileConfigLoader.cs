using Tiara.Core;

namespace Tiara.Mobile.Services;

/// <summary>
/// Mobile config wiring around the UI-free <see cref="ConfigStore"/> (Step 20): the
/// shipped <c>gameconfig.default.json</c> (copied to the app data dir by
/// <see cref="MobileAssetBootstrap"/>), overridden wholesale by the user's
/// <c>config.json</c> written by the Settings page — the same two-layer scheme as the
/// WPF app's <c>AppConfigLoader</c>, rooted at the app data directory instead of
/// <c>%AppData%</c>. Includes the same Step 19 migration: configs pinned to the
/// legacy <c>words-10k.txt</c> default resolve to the game-grade list.
/// </summary>
/// <remarks>
/// Self-healing like the WPF loader: an unreadable layer (corrupt/truncated JSON)
/// falls back to the next one instead of failing — a broken user config is preserved
/// as <c>config.json.broken</c> and the built-in defaults apply.
/// </remarks>
public static class MobileConfigLoader
{
    /// <summary>The dictionary that was the shipped default before Step 19 (see the technical plan).</summary>
    public const string LegacyDefaultWordListPath = "data/words-10k.txt";

    /// <summary>
    /// The effective configuration: shipped defaults, replaced by the user file when
    /// one exists and is readable. Missing files are not errors (Core defaults apply);
    /// unreadable ones self-heal to the next layer (see the class remarks).
    /// </summary>
    public static GameConfig LoadEffective()
    {
        var config = ConfigStore.TryLoad(MobilePaths.DefaultConfigPath, out var shipped)
            ? MigrateLegacyWordList(shipped!)
            : GameConfig.Default;

        if (File.Exists(MobilePaths.UserConfigPath))
        {
            if (ConfigStore.TryLoad(MobilePaths.UserConfigPath, out var user))
            {
                config = MigrateLegacyWordList(user!);
            }
            else
            {
                System.Diagnostics.Debug.WriteLine(
                    $"User config '{MobilePaths.UserConfigPath}' is unreadable — " +
                    "preserved as .broken, continuing with defaults.");
                TryPreserveBrokenUserConfig();
            }
        }

        return config;
    }

    private static void TryPreserveBrokenUserConfig()
    {
        try
        {
            File.Move(MobilePaths.UserConfigPath, MobilePaths.UserConfigPath + ".broken", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort — a locked file stays put; it will just be re-checked next launch.
        }
    }

    /// <summary>Rewrites the exact legacy default word-list path to the current default; any other path passes through.</summary>
    private static GameConfig MigrateLegacyWordList(GameConfig config) =>
        string.Equals(config.WordListPath, LegacyDefaultWordListPath, StringComparison.Ordinal)
            ? config with { WordListPath = GameConfig.Default.WordListPath }
            : config;
}
