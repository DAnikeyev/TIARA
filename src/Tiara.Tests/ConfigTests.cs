using Tiara.Core;

namespace Tiara.Tests;

public class ConfigTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void SaveThenLoad_RoundTripsAllValues()
    {
        var config = new GameConfig
        {
            BoardSize = 6,
            Letters = "aAbBcCdD",
            MinWordLength = 4,
            WordListPath = "data/custom.txt",
            Seed = 1234,
            SpawnAttempts = 25,
            AnimationMs = new AnimationTimings { Swap = 90, Remove = 120, Fall = 150, Spawn = 80 },
        };
        var path = Path.Combine(_dir.Path, "config.json");

        ConfigStore.Save(config, path);
        var loaded = ConfigStore.Load(path);

        // Letters are upper-case normalized on the way through; everything else is verbatim.
        Assert.Equal(config with { Letters = "AABBCCDD" }, loaded);
        Assert.Equal(1234, loaded.Seed);
        Assert.Equal(90, loaded.AnimationMs.Swap);
        Assert.Equal(80, loaded.AnimationMs.Spawn);
    }

    [Fact]
    public void Save_WritesCamelCaseJson()
    {
        var path = Path.Combine(_dir.Path, "config.json");
        ConfigStore.Save(GameConfig.Default, path);
        var json = File.ReadAllText(path);

        Assert.Contains("\"boardSize\": 8", json);
        Assert.Contains("\"letters\": \"" + LetterBag.DefaultLetters + "\"", json);
        Assert.Contains("\"luck\": 0.5", json);
        Assert.Contains("\"mutationMode\": \"smartBottomRow\"", json);
        Assert.Contains("\"minWordLength\": 5", json);
        Assert.Contains("\"wordListPath\": \"data/words-game.txt\"", json);
        Assert.Contains("\"seed\": null", json);
        Assert.Contains("\"spawnAttempts\": 60", json);
        Assert.Contains("\"maxComboWaves\": 10", json);
        Assert.Contains("\"allowCombos\": true", json);
        Assert.Contains("\"allowBentPaths\": true", json);
        Assert.Contains("\"animationMs\"", json);
        Assert.Contains("\"swap\": 180", json);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var loaded = ConfigStore.Load(Path.Combine(_dir.Path, "does-not-exist.json"));

        Assert.Equal(GameConfig.Default, loaded);
        Assert.Null(loaded.Seed);
        Assert.Equal(8, loaded.BoardSize);
        Assert.Equal(LetterBag.DefaultLetters, loaded.Letters);
    }

    [Fact]
    public void Load_PartialFile_KeepsDefaultsForOmittedMembers()
    {
        var path = Path.Combine(_dir.Path, "partial.json");
        File.WriteAllText(path, """{ "boardSize": 5, "seed": 77 }""");

        var loaded = ConfigStore.Load(path);

        Assert.Equal(GameConfig.Default with { BoardSize = 5, Seed = 77 }, loaded);
    }

    [Fact]
    public void Load_OmittedMaxComboWaves_DefaultsToTen()
    {
        // Step 17: configs written before the combo cap existed have no
        // maxComboWaves member — they must load with the default cap of 10.
        var path = Path.Combine(_dir.Path, "pre-step17.json");
        File.WriteAllText(path, """{ "boardSize": 6, "letters": "AB", "minWordLength": 3 }""");

        Assert.Equal(10, ConfigStore.Load(path).MaxComboWaves);
    }

    [Fact]
    public void Toggles_DefaultTrue_PersistOff_RoundTrip()
    {
        // Step 23: both gameplay toggles default on…
        Assert.True(GameConfig.Default.AllowCombos);
        Assert.True(GameConfig.Default.AllowBentPaths);

        // …configs written before they existed keep the defaults…
        var legacyPath = Path.Combine(_dir.Path, "pre-step23.json");
        File.WriteAllText(legacyPath, """{ "boardSize": 6, "letters": "AB", "minWordLength": 3 }""");
        var legacy = ConfigStore.Load(legacyPath);
        Assert.True(legacy.AllowCombos);
        Assert.True(legacy.AllowBentPaths);

        // …and switching both off survives the save/load round-trip as camelCase JSON.
        var path = Path.Combine(_dir.Path, "toggles-off.json");
        ConfigStore.Save(GameConfig.Default with { AllowCombos = false, AllowBentPaths = false }, path);

        var json = File.ReadAllText(path);
        Assert.Contains("\"allowCombos\": false", json);
        Assert.Contains("\"allowBentPaths\": false", json);

        var loaded = ConfigStore.Load(path);
        Assert.False(loaded.AllowCombos);
        Assert.False(loaded.AllowBentPaths);
    }

    [Theory]
    [InlineData("""{ "boardSize": 2 }""", "BoardSize")]
    [InlineData("""{ "boardSize": 21 }""", "BoardSize")]
    [InlineData("""{ "letters": "" }""", "Letters")]
    [InlineData("""{ "letters": "   " }""", "Letters")]
    [InlineData("""{ "letters": null }""", "Letters")]
    [InlineData("""{ "letters": "ABC1DEF" }""", "Letters")]
    [InlineData("""{ "letters": "AB-DEF" }""", "Letters")]
    [InlineData("""{ "minWordLength": 2 }""", "MinWordLength")]
    [InlineData("""{ "boardSize": 8, "minWordLength": 17 }""", "MinWordLength")]
    [InlineData("""{ "maxComboWaves": 0 }""", "MaxComboWaves")]
    [InlineData("""{ "maxComboWaves": 1001 }""", "MaxComboWaves")]
    public void Load_InvalidValues_ThrowConfigException(string json, string messageFragment)
    {
        var path = Path.Combine(_dir.Path, "invalid.json");
        File.WriteAllText(path, json);

        var ex = Assert.Throws<ConfigException>(() => ConfigStore.Load(path));
        Assert.Contains(messageFragment, ex.Message);
    }

    [Fact]
    public void Load_MalformedJson_ThrowsConfigException()
    {
        var path = Path.Combine(_dir.Path, "broken.json");
        File.WriteAllText(path, "{ this is ] not json");

        var ex = Assert.Throws<ConfigException>(() => ConfigStore.Load(path));
        Assert.Contains("not valid JSON", ex.Message);
    }

    [Fact]
    public void Save_InvalidConfig_ThrowsConfigException()
    {
        var bad = GameConfig.Default with { BoardSize = 99 };
        var path = Path.Combine(_dir.Path, "never-written.json");

        Assert.Throws<ConfigException>(() => ConfigStore.Save(bad, path));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Load_CommittedDefaultFile_MatchesDefaults()
    {
        var repoRoot = FindRepoRoot();
        var path = Path.Combine(repoRoot, "data", "gameconfig.default.json");
        Assert.True(File.Exists(path), $"expected committed default config at {path}");

        Assert.Equal(GameConfig.Default, ConfigStore.Load(path));
    }

    [Fact]
    public void TryLoad_ValidFile_ReturnsTrueWithConfig()
    {
        var path = Path.Combine(_dir.Path, "config.json");
        ConfigStore.Save(GameConfig.Default with { BoardSize = 6 }, path);

        var ok = ConfigStore.TryLoad(path, out var config);

        Assert.True(ok);
        Assert.NotNull(config);
        Assert.Equal(6, config!.BoardSize);
    }

    [Fact]
    public void TryLoad_MissingFile_ReturnsFalse()
    {
        var ok = ConfigStore.TryLoad(Path.Combine(_dir.Path, "absent.json"), out var config);

        Assert.False(ok);
        Assert.Null(config);
    }

    [Theory]
    [InlineData("")]                                   // empty file
    [InlineData("   \n\t")]                            // whitespace only
    [InlineData("\0\0\0\0\0\0\0\0")]                   // zero-filled (truncated by a crash)
    [InlineData("{ not json at all")]                  // garbage
    public void TryLoad_UnreadableFile_ReturnsFalseWithoutThrowing(string content)
    {
        var path = Path.Combine(_dir.Path, "config.json");
        File.WriteAllText(path, content);

        var ok = ConfigStore.TryLoad(path, out var config);

        Assert.False(ok);
        Assert.Null(config);
    }

    [Fact]
    public void TryLoad_ValidJsonFailingValidation_ReturnsFalse()
    {
        var path = Path.Combine(_dir.Path, "config.json");
        File.WriteAllText(path, """{ "boardSize": 99 }"""); // parses, but violates Validate()

        var ok = ConfigStore.TryLoad(path, out var config);

        Assert.False(ok);
        Assert.Null(config);
    }

    [Fact]
    public void Load_LeadingBomCharacter_IsTolerated()
    {
        // Double-BOM files (an editor or write appending another preamble) leave one
        // U+FEFF character after reading — the deserializer must not choke on it.
        var path = Path.Combine(_dir.Path, "bom.json");
        File.WriteAllText(path, "\uFEFF{ \"boardSize\": 6, \"minWordLength\": 3 }");

        var loaded = ConfigStore.Load(path);

        Assert.Equal(6, loaded.BoardSize);
        Assert.Equal(3, loaded.MinWordLength);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Tiara.sln")))
                return dir.FullName;
        }

        throw new InvalidOperationException($"Could not locate repository root above {AppContext.BaseDirectory}");
    }
}
