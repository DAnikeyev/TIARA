using System.IO;
using Tiara.Core;

namespace Tiara.App;

/// <summary>
/// One composed game: the engine plus the dictionary it plays over (its
/// <see cref="DictionaryService.Count"/> feeds the title-bar word count).
/// </summary>
public sealed record GameComposition(GameEngine Engine, DictionaryService Dictionary, int WordCount)
{
}

/// <summary>
/// One composed word-trail game (branch <c>word-trail</c>): the trail engine plus its
/// dictionary — the same three-slot shape as <see cref="GameComposition"/> so the
/// window treats both identically wherever only the dictionary count matters.
/// </summary>
public sealed record TrailGameComposition(WordTrailEngine Engine, DictionaryService Dictionary, int WordCount)
{
}

/// <summary>
/// App-side composition: resolves the configured word list, builds (and caches per
/// file, so switching settings back and forth never rebuilds a trie) the dictionary,
/// and installs a fresh engine from a validated config. Used at startup, when
/// settings are applied, and when a seeded game restarts. Failures throw
/// <see cref="ConfigException"/> (bad config, missing word list, word list with no
/// usable words) or <see cref="IOException"/> — callers surface one MessageBox.
/// </summary>
public static class GameSetup
{
    private static readonly Dictionary<string, DictionaryService> DictionariesByPath = new();

    /// <summary>
    /// Config → playable game. The word list is resolved by
    /// <see cref="AppConfigLoader.ResolveWordListPath"/>, the trie loaded once per
    /// file, the rng seeded from <see cref="GameConfig.Seed"/> (null = time-seeded),
    /// and the engine built with its first board (solvability-retried per config).
    /// </summary>
    public static GameComposition Compose(GameConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var wordListPath = AppConfigLoader.ResolveWordListPath(config);
        var dictionary = LoadDictionary(wordListPath);

        var rng = config.Seed is int seed ? new StandardRandom(seed) : new StandardRandom();
        var engine = new GameEngine(config, new WordFinder(dictionary.Trie), rng);
        return new GameComposition(engine, dictionary, dictionary.Count);
    }

    /// <summary>
    /// Word-trail variant (branch <c>word-trail</c>): same resolution/caching/seeding
    /// as <see cref="Compose"/>, but the engine is the drag-to-trace one and the board
    /// generation retries against the trail solver instead of valid swaps.
    /// </summary>
    public static TrailGameComposition ComposeTrail(GameConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var wordListPath = AppConfigLoader.ResolveWordListPath(config);
        var dictionary = LoadDictionary(wordListPath);

        var rng = config.Seed is int seed ? new StandardRandom(seed) : new StandardRandom();
        var engine = new WordTrailEngine(config, dictionary.Trie, rng);
        return new TrailGameComposition(engine, dictionary, dictionary.Count);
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
