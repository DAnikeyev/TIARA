using Tiara.Core;

namespace Tiara.Mobile.Services;

/// <summary>
/// One composed mobile game: the trail engine plus the dictionary it plays over (its
/// <see cref="DictionaryService.Count"/> feeds the header's word count) — the mobile
/// twin of the WPF project's TrailGameComposition record.
/// </summary>
public sealed record MobileGameComposition(WordTrailEngine Engine, DictionaryService Dictionary, int WordCount);

/// <summary>
/// App-side composition (Step 20, trail mode since Step 25/26): resolves the configured
/// word list inside the app data directory, builds (and caches per file, so switching
/// settings back and forth never rebuilds a trie) the dictionary, and installs a fresh
/// <see cref="WordTrailEngine"/> from a validated config — the mobile twin of the WPF
/// project's <c>GameSetup.ComposeTrail</c>, which cannot be referenced here
/// (net8.0-windows). The engine builds its own smart-drop planner (luck + smart reroll
/// work on mobile exactly like on the desktop). Failures throw
/// <see cref="ConfigException"/> (bad config, missing word list, word list with no
/// usable words) or <see cref="IOException"/>; the game page surfaces them without
/// dropping the running game.
/// </summary>
public static class MobileGameSetup
{
    private static readonly Dictionary<string, DictionaryService> DictionariesByPath = new();

    /// <summary>Config → playable game. Rng seeded from <see cref="GameConfig.Seed"/> (null = time-seeded).</summary>
    public static MobileGameComposition Compose(GameConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var wordListPath = ResolveWordListPath(config);
        var dictionary = LoadDictionary(wordListPath);

        var rng = config.Seed is int seed ? new StandardRandom(seed) : new StandardRandom();
        var engine = new WordTrailEngine(config, dictionary.Trie, rng);
        return new MobileGameComposition(engine, dictionary, dictionary.Count);
    }

    /// <summary>
    /// Resolves <see cref="GameConfig.WordListPath"/> against the app data directory
    /// (where <see cref="MobileAssetBootstrap"/> put the bundled lists). Throws
    /// <see cref="ConfigException"/> when no such file exists — the game is unplayable
    /// without a dictionary.
    /// </summary>
    public static string ResolveWordListPath(GameConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var candidate = MobilePaths.ResolveInAppData(config.WordListPath);
        if (!File.Exists(candidate))
            throw new ConfigException(
                $"Word list '{config.WordListPath}' not found in the app data directory " +
                $"('{FileSystem.AppDataDirectory}'). The bundled lists are data/words-game.txt, " +
                "data/words-10k.txt and data/words-full.txt.");

        return candidate;
    }

    private static DictionaryService LoadDictionary(string resolvedPath)
    {
        if (DictionariesByPath.TryGetValue(resolvedPath, out var cached))
            return cached;

        var dictionary = new DictionaryService(resolvedPath);
        if (dictionary.Count == 0)
            throw new ConfigException(
                $"Word list '{resolvedPath}' contains no usable words (only lines of a-z count).");

        DictionariesByPath[resolvedPath] = dictionary;
        return dictionary;
    }
}
