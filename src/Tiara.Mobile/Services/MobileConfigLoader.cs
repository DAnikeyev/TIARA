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
public static class MobileConfigLoader
{
    /// <summary>The dictionary that was the shipped default before Step 19 (see the technical plan).</summary>
    public const string LegacyDefaultWordListPath = "data/words-10k.txt";

    /// <summary>
    /// The effective configuration: shipped defaults, replaced by the user file when
    /// one exists. Missing files are not errors (Core defaults apply); invalid ones
    /// throw <see cref="ConfigException"/> for the game page to surface.
    /// </summary>
    public static GameConfig LoadEffective()
    {
        var config = MigrateLegacyWordList(ConfigStore.Load(MobilePaths.DefaultConfigPath));
        if (File.Exists(MobilePaths.UserConfigPath))
            config = MigrateLegacyWordList(ConfigStore.Load(MobilePaths.UserConfigPath));

        return config;
    }

    /// <summary>Rewrites the exact legacy default word-list path to the current default; any other path passes through.</summary>
    private static GameConfig MigrateLegacyWordList(GameConfig config) =>
        string.Equals(config.WordListPath, LegacyDefaultWordListPath, StringComparison.Ordinal)
            ? config with { WordListPath = GameConfig.Default.WordListPath }
            : config;
}
