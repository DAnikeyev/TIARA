using System.Text.Json;

namespace Tiara.Mobile.Services;

/// <summary>
/// The persisted bests (Step 20): all-time high score plus the best combo and longest
/// word recorded with it — the mobile re-implementation of the WPF project's
/// ScoreStore (which cannot be referenced: Tiara.App is net8.0-windows). Same JSON
/// shape (<c>{ "highScore": 1, "bestCombo": 2, "longestWord": "laser" }</c>,
/// camelCase like <see cref="Tiara.Core.ConfigStore"/>), stored in the app data
/// directory so desktop and phone bests are fully independent installs.
/// </summary>
public sealed record MobileHighScoreEntry(int HighScore, int BestCombo, string LongestWord)
{
    /// <summary>The nothing-recorded-yet entry — what Load returns for a missing or corrupt file.</summary>
    public static MobileHighScoreEntry Empty { get; } = new(0, 0, string.Empty);
}

/// <summary>
/// Loads/saves the high score file in the app data directory. A high score is a
/// nicety, not a critical file: <see cref="Load"/> NEVER throws and
/// <see cref="Save"/>/<see cref="Reset"/> swallow expected IO failures rather than
/// take the game down — identical semantics to the WPF store.
/// </summary>
public static class MobileScoreStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true, // tolerate hand-edited files using PascalCase
        WriteIndented = true,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Reads the stored bests. A missing, unreadable or invalid file all yield
    /// <see cref="MobileHighScoreEntry.Empty"/>; surviving members are sanitized
    /// (negative numbers clamp to 0, a null longestWord becomes the empty string).
    /// </summary>
    public static MobileHighScoreEntry Load()
    {
        try
        {
            if (!File.Exists(MobilePaths.HighScorePath))
                return MobileHighScoreEntry.Empty;

            var json = File.ReadAllText(MobilePaths.HighScorePath);
            return Sanitize(JsonSerializer.Deserialize<MobileHighScoreEntry>(json, SerializerOptions));
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException
            or UnauthorizedAccessException or NotSupportedException)
        {
            return MobileHighScoreEntry.Empty; // corrupt/unreadable ≡ nothing recorded
        }
    }

    /// <summary>Writes the entry, sanitized, creating the directory as needed. IO failures are silently dropped.</summary>
    public static void Save(MobileHighScoreEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        try
        {
            Directory.CreateDirectory(FileSystem.AppDataDirectory);
            File.WriteAllText(MobilePaths.HighScorePath, JsonSerializer.Serialize(Sanitize(entry), SerializerOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A high score must never crash the game over a small file it cannot write.
        }
    }

    /// <summary>Deletes the stored entry; never throws.</summary>
    public static void Reset()
    {
        try
        {
            if (File.Exists(MobilePaths.HighScorePath))
                File.Delete(MobilePaths.HighScorePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing to do: Load's corrupt/locked-file tolerance covers this too.
        }
    }

    /// <summary>Clamps an entry to displayable values; null (JSON <c>null</c>) becomes Empty.</summary>
    private static MobileHighScoreEntry Sanitize(MobileHighScoreEntry? entry) =>
        entry is null
            ? MobileHighScoreEntry.Empty
            : new MobileHighScoreEntry(
                Math.Max(0, entry.HighScore),
                Math.Max(0, entry.BestCombo),
                entry.LongestWord ?? string.Empty);
}
