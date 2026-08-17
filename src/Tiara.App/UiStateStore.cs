using System.IO;
using System.Text.Json;
using System.Windows;

namespace Tiara.App;

/// <summary>
/// The persisted window placement (Step 15): where the main window sat when it was
/// closed. Serialized to <c>%AppData%/Tiara/uistate.json</c> as
/// <c>{ "windowLeft": 100, "windowTop": 50, "windowWidth": 900, "windowHeight": 700 }</c>
/// — camelCase like the config and high-score files, so the folder reads like
/// siblings a user could hand-edit.
/// </summary>
public sealed record UiState(double WindowLeft, double WindowTop, double WindowWidth, double WindowHeight)
{
}

/// <summary>
/// Loads/saves the window placement file in the same <c>%AppData%/Tiara</c> folder
/// as the config and high score (see <see cref="AppConfigLoader.UserConfigDirectory"/>),
/// mirroring <see cref="ScoreStore"/>'s conventions. A placement is a nicety, not a
/// critical file: <see cref="Load"/> NEVER throws — missing, unreadable or corrupt
/// yields <c>null</c> (the window then sizes to content, centered, as on a first
/// run) — and <see cref="Save"/> swallows expected IO failures rather than take the
/// game down. Restoring is the caller's job, clamped through
/// <see cref="ClampToScreen"/> so a monitor change cannot strand the window.
/// </summary>
public static class UiStateStore
{
    /// <summary>The window placement file, next to the user config in %AppData%/Tiara.</summary>
    public static string UiStatePath { get; } = Path.Combine(
        AppConfigLoader.UserConfigDirectory, "uistate.json");

    /// <summary>
    /// A stored extent smaller than this is treated as corrupt (a real TIARA window
    /// is never that small), so garbage dimensions cannot shrink the window to a sliver.
    /// </summary>
    private const double MinStoredExtent = 100;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true, // tolerate hand-edited files using PascalCase
        WriteIndented = true,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Reads the stored placement, or null when there is nothing usable: no file,
    /// unreadable file, invalid JSON, or absurd values (NaN/infinite members or a
    /// width/height below <see cref="MinStoredExtent"/>). Never throws — a broken
    /// placement must never keep the game from starting.
    /// </summary>
    public static UiState? Load()
    {
        try
        {
            if (!File.Exists(UiStatePath))
                return null;

            var state = JsonSerializer.Deserialize<UiState>(File.ReadAllText(UiStatePath), SerializerOptions);
            return IsUsable(state) ? state : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException
            or UnauthorizedAccessException or NotSupportedException)
        {
            return null; // corrupt/unreadable ≡ nothing stored
        }
    }

    /// <summary>
    /// Writes the placement (creating the Tiara directory as needed), coordinates
    /// rounded to whole DIPs — WPF rounds window sizes anyway, so the file stays
    /// hand-editable without losing anything. An IO failure (full disk, locked file)
    /// is silently dropped: only the persistence is lost, never the game.
    /// </summary>
    public static void Save(UiState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        try
        {
            Directory.CreateDirectory(AppConfigLoader.UserConfigDirectory);
            File.WriteAllText(UiStatePath, JsonSerializer.Serialize(
                new UiState(
                    Math.Round(state.WindowLeft),
                    Math.Round(state.WindowTop),
                    Math.Round(state.WindowWidth),
                    Math.Round(state.WindowHeight)),
                SerializerOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A window placement must never crash the game over a small file it cannot write.
        }
    }

    /// <summary>
    /// Clamps a placement into a screen rectangle (the primary screen's work area in
    /// the app): the size never exceeds the screen, and the origin never leaves the
    /// screen — a placement saved on a monitor that is gone comes back fully visible.
    /// Pure math, no <see cref="SystemParameters"/>, so tooling can verify the
    /// clamping against a synthetic screen.
    /// </summary>
    public static UiState ClampToScreen(UiState state, Rect screen)
    {
        ArgumentNullException.ThrowIfNull(state);

        var width = Math.Min(Math.Max(state.WindowWidth, 1), screen.Width);
        var height = Math.Min(Math.Max(state.WindowHeight, 1), screen.Height);
        var left = Math.Min(Math.Max(state.WindowLeft, screen.Left), screen.Right - width);
        var top = Math.Min(Math.Max(state.WindowTop, screen.Top), screen.Bottom - height);
        return new UiState(left, top, width, height);
    }

    /// <summary>All four members finite and the size plausible for a real window.</summary>
    private static bool IsUsable(UiState? state) =>
        state is not null
        && IsFinite(state.WindowLeft) && IsFinite(state.WindowTop)
        && IsFinite(state.WindowWidth) && IsFinite(state.WindowHeight)
        && state.WindowWidth >= MinStoredExtent && state.WindowHeight >= MinStoredExtent;

    private static bool IsFinite(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value);
}
