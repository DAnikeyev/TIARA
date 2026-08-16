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
