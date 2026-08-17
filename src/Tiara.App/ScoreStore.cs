using System.IO;
using System.Text.Json;

namespace Tiara.App;

/// <summary>
/// The persisted bests (Step 14): the all-time high score plus, alongside it, the
/// best combo and longest word recorded with it. Serialized to
/// <c>%AppData%/Tiara/highscore.json</c> as <c>{ "highScore": 1234, "bestCombo": 2,
/// "longestWord": "laser" }</c> — camelCase like the config store, so the files look
/// like siblings a user could hand-edit.
/// </summary>
public sealed record HighScoreEntry(int HighScore, int BestCombo, string LongestWord)
{
    /// <summary>
    /// The nothing-recorded-yet entry — exactly what <see cref="ScoreStore.Load"/>
    /// returns for a missing or corrupt file.
    /// </summary>
    public static HighScoreEntry Empty { get; } = new(0, 0, string.Empty);
}

/// <summary>
/// Loads/saves the high score file in the same <c>%AppData%/Tiara</c> folder as the
/// config (see <see cref="AppConfigLoader.UserConfigDirectory"/>), mirroring
/// <see cref="Tiara.Core.ConfigStore"/>'s JSON conventions. A high score is a
/// nicety, not a critical file: <see cref="Load"/> NEVER throws — a missing,
/// unreadable or corrupt file simply yields <see cref="HighScoreEntry.Empty"/> —
/// and <see cref="Save"/>/<see cref="Reset"/> swallow expected IO failures rather
/// than take the game down. Kept UI-free (pure BCL) so a headless harness can
/// exercise it directly.
/// </summary>
public static class ScoreStore
{
    /// <summary>The high score file, next to the user config in %AppData%/Tiara.</summary>
    public static string HighScorePath { get; } = Path.Combine(
        AppConfigLoader.UserConfigDirectory, "highscore.json");

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true, // tolerate hand-edited files using PascalCase
        WriteIndented = true,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Reads the stored bests. A missing file, unreadable file or invalid JSON all
    /// yield <see cref="HighScoreEntry.Empty"/> — never an exception (the game must
    /// start even with a mangled file). Surviving members are sanitized (negative
    /// numbers clamp to 0, a null longestWord becomes the empty string).
    /// </summary>
    public static HighScoreEntry Load()
    {
        try
        {
            if (!File.Exists(HighScorePath))
                return HighScoreEntry.Empty;

            var json = File.ReadAllText(HighScorePath);
            return Sanitize(JsonSerializer.Deserialize<HighScoreEntry>(json, SerializerOptions));
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException
            or UnauthorizedAccessException or NotSupportedException)
        {
            return HighScoreEntry.Empty; // corrupt/unreadable ≡ nothing recorded
        }
    }

    /// <summary>
    /// Writes the entry (creating the Tiara directory as needed), sanitized the same
    /// way <see cref="Load"/> sanitizes. An IO failure (full disk, locked file) is
    /// silently dropped — the round keeps playing; only the persistence is lost.
    /// </summary>
    public static void Save(HighScoreEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        try
        {
            Directory.CreateDirectory(AppConfigLoader.UserConfigDirectory);
            File.WriteAllText(HighScorePath, JsonSerializer.Serialize(Sanitize(entry), SerializerOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A high score must never crash the game over a small file it cannot write.
        }
    }

    /// <summary>
    /// Deletes the stored entry — afterwards <see cref="Load"/> reports
    /// <see cref="HighScoreEntry.Empty"/> again. Never throws (an undeletable file
    /// simply keeps its contents; the game state still resets).
    /// </summary>
    public static void Reset()
    {
        try
        {
            if (File.Exists(HighScorePath))
                File.Delete(HighScorePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing to do: Load's corrupt/locked-file tolerance covers this too.
        }
    }

    /// <summary>Clamps an entry to displayable values; null (JSON <c>null</c> or a null member) becomes Empty.</summary>
    private static HighScoreEntry Sanitize(HighScoreEntry? entry) =>
        entry is null
            ? HighScoreEntry.Empty
            : new HighScoreEntry(
                Math.Max(0, entry.HighScore),
                Math.Max(0, entry.BestCombo),
                entry.LongestWord ?? string.Empty);
}
