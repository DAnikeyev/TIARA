namespace Tiara.Mobile.Services;

/// <summary>
/// First-run data bootstrap (Step 20): the word lists and default config are bundled
/// as MAUI assets inside the APK; this copies each one into the app's data directory
/// (<see cref="MobilePaths.DataDir"/>) when missing. From then on the game reads the
/// copies — Core's <see cref="Tiara.Core.ConfigStore"/> and
/// <see cref="Tiara.Core.DictionaryService"/> work on them unchanged, and a user (or
/// adb push) can even replace them. Runs on a background thread during composition.
/// </summary>
public static class MobileAssetBootstrap
{
    /// <summary>The bundled asset names (flat — LogicalName in the csproj drops the repo's <c>data/</c> prefix).</summary>
    public static IReadOnlyList<string> AssetNames { get; } =
        new[] { "words-game.txt", "words-10k.txt", "words-full.txt", "gameconfig.default.json" };

    /// <summary>Copies every missing asset into the app data directory. Idempotent; re-runs are cheap.</summary>
    public static async Task EnsureDataAsync()
    {
        Directory.CreateDirectory(MobilePaths.DataDir);

        foreach (var name in AssetNames)
        {
            var target = Path.Combine(MobilePaths.DataDir, name);
            if (File.Exists(target))
                continue;

            await using var source = await FileSystem.OpenAppPackageFileAsync(name);
            await using var output = File.Create(target);
            await source.CopyToAsync(output);
        }
    }
}
