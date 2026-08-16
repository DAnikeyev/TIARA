using System.IO;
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
public static class AppConfigLoader
{
    /// <summary>Directory of the per-user override file; created by the Settings window in Step 08.</summary>
    public static string UserConfigDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tiara");

    /// <summary>The per-user override file; when present it replaces the shipped defaults wholesale.</summary>
    public static string UserConfigPath { get; } = Path.Combine(UserConfigDirectory, "config.json");

    /// <summary>
    /// Loads the effective configuration: the shipped defaults, replaced by the user
    /// file when one exists. Missing files are not errors (defaults apply); files that
    /// are invalid JSON or violate a validation rule throw <see cref="ConfigException"/>
    /// for the caller (startup) to surface. A user file that omits members gets
    /// <see cref="GameConfig.Default"/> values for them, which equal the shipped defaults.
    /// </summary>
    public static GameConfig LoadEffective()
    {
        var config = ConfigStore.Load(DefaultConfigPath);
        if (File.Exists(UserConfigPath))
            config = ConfigStore.Load(UserConfigPath);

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
