using System.Text.Json;

namespace Tiara.Core;

/// <summary>
/// Loads/saves <see cref="GameConfig"/> as camelCase JSON. Kept in Tiara.Core (no UI
/// dependencies) so the config round-trip is unit-testable; the WPF settings window calls into it.
/// </summary>
public static class ConfigStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true, // tolerate hand-edited files using PascalCase
        WriteIndented = true,
        AllowTrailingCommas = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>
    /// Reads a config file. A missing file yields <see cref="GameConfig.Default"/>.
    /// Letters are upper-case normalized, then the result is validated — invalid files
    /// throw <see cref="ConfigException"/>. Omitted JSON members keep their defaults.
    /// </summary>
    public static GameConfig Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!File.Exists(path))
            return GameConfig.Default;

        GameConfig? config;
        try
        {
            var json = File.ReadAllText(path);
            // A stray leading BOM character (double-BOM files from appended writes,
            // some editors) would fail the deserializer before any content is seen.
            if (json.Length > 0 && json[0] == '\uFEFF')
                json = json.Substring(1);
            config = JsonSerializer.Deserialize<GameConfig>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new ConfigException($"Config file '{path}' is not valid JSON: {ex.Message}", ex);
        }

        if (config is null)
            return GameConfig.Default;

        var normalized = Normalize(config);
        normalized.Validate();
        return normalized;
    }

    /// <summary>
    /// Non-throwing variant of <see cref="Load"/> for user-supplied override files:
    /// true plus the config when the file exists and loads/validates cleanly; false
    /// when it is missing, unreadable, not valid JSON, or fails validation.
    /// Composition roots use this to fall back to defaults on a corrupt user config
    /// (e.g. truncated by a crash) instead of failing startup.
    /// </summary>
    public static bool TryLoad(string path, out GameConfig? config)
    {
        ArgumentNullException.ThrowIfNull(path);

        config = null;
        if (!File.Exists(path))
            return false;

        try
        {
            config = Load(path);
            return true;
        }
        catch (Exception ex) when (ex is ConfigException or IOException or UnauthorizedAccessException)
        {
            config = null;
            return false;
        }
    }

    /// <summary>
    /// Writes a config file (creating parent directories as needed). Letters are
    /// upper-case normalized and the config is validated before writing, so every
    /// file produced here can be loaded back.
    /// </summary>
    public static void Save(GameConfig config, string path)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(path);

        var normalized = Normalize(config);
        normalized.Validate();

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(path, JsonSerializer.Serialize(normalized, SerializerOptions));
    }

    internal static GameConfig Normalize(GameConfig config) =>
        config with { Letters = (config.Letters ?? string.Empty).Trim().ToUpperInvariant() };
}
