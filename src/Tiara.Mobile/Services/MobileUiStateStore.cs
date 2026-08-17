using System.Text.Json;

namespace Tiara.Mobile.Services;

/// <summary>
/// The thin mobile ui-state (Step 20): on a phone there is no window to remember, so
/// the meaningful surviving state is the running round's summary — words, moves,
/// best combo, longest word — persisted after every finished move and shown again on
/// the next launch until the first new move resets it. (The board itself is engine
/// state and deliberately not persisted: <see cref="Tiara.Core.GameEngine"/> owns the
/// score and its RNG stream, so a faithful mid-round resume is not possible without
/// touching Core.) Same never-throw, camelCase JSON conventions as the other stores.
/// </summary>
public sealed record MobileUiState(int Words, int Moves, int BestCombo, string LongestWord, DateTime SavedAtUtc)
{
    public static MobileUiState Empty { get; } = new(0, 0, 0, string.Empty, DateTime.MinValue);
}

public static class MobileUiStateStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        AllowTrailingCommas = true,
    };

    /// <summary>The stored round summary; <see cref="MobileUiState.Empty"/> when missing or corrupt.</summary>
    public static MobileUiState Load()
    {
        try
        {
            if (!File.Exists(MobilePaths.UiStatePath))
                return MobileUiState.Empty;

            var json = File.ReadAllText(MobilePaths.UiStatePath);
            var state = JsonSerializer.Deserialize<MobileUiState>(json, SerializerOptions);
            return state is null
                ? MobileUiState.Empty
                : new MobileUiState(
                    Math.Max(0, state.Words),
                    Math.Max(0, state.Moves),
                    Math.Max(0, state.BestCombo),
                    state.LongestWord ?? string.Empty,
                    state.SavedAtUtc);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException
            or UnauthorizedAccessException or NotSupportedException)
        {
            return MobileUiState.Empty; // corrupt/unreadable ≡ nothing recorded
        }
    }

    /// <summary>Persists the round summary; IO failures are silently dropped (a nicety, never critical).</summary>
    public static void Save(MobileUiState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        try
        {
            Directory.CreateDirectory(FileSystem.AppDataDirectory);
            File.WriteAllText(MobilePaths.UiStatePath, JsonSerializer.Serialize(state, SerializerOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Losing the round summary must never take the game down.
        }
    }
}
