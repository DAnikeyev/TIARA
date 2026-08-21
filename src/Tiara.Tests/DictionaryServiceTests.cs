using System.Text;
using Tiara.Core;

namespace Tiara.Tests;

public class DictionaryServiceTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Load_TrimsLowercasesAndSkipsNonAlphaLines()
    {
        var path = Path.Combine(_dir.Path, "words.txt");
        File.WriteAllText(
            path,
            "  Hello \r\nWorld\ncafé\ndon't\n12345\n\nhello\nÜBER\ncat\r\n");

        var service = new DictionaryService(path);

        // "hello" and "HELLO" collapse; accented/punctuated/numeric lines are skipped.
        Assert.Equal(3, service.Count);
        Assert.Equal(new[] { "hello", "world", "cat" }, service.Words);

        var node = service.Root;
        foreach (var ch in "HELLO") // service trie walks upper-case board letters too
        {
            Assert.True(service.Trie.TryWalk(node, ch, out var next), $"walking '{ch}'");
            node = next!;
        }

        Assert.True(node.IsWord);
        Assert.Equal("hello", node.Word);
        Assert.Equal(5, service.Trie.MaxDepth);
    }

    [Fact]
    public void Load_FileWithNoValidWords_YieldsEmptyTrie()
    {
        var path = Path.Combine(_dir.Path, "empty.txt");
        File.WriteAllText(path, "\n  \n---\nABC1\n");

        var service = new DictionaryService(path);

        Assert.Equal(0, service.Count);
        Assert.Empty(service.Words);
    }

    [Fact]
    public void Load_MissingFile_ThrowsFileNotFound()
    {
        var path = Path.Combine(_dir.Path, "nope.txt");
        Assert.Throws<FileNotFoundException>(() => new DictionaryService(path));
    }

    /// <summary>
    /// Step 21 hardening: a UTF-8 BOM in front of the first word must be eaten by
    /// the reader, not glued onto the first line (which would silently drop that word).
    /// </summary>
    [Fact]
    public void Load_Utf8BomPrefix_FirstWordLoadsCleanly()
    {
        var path = Path.Combine(_dir.Path, "bom.txt");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("crane\r\nlaser\n")]);

        var service = new DictionaryService(path);

        Assert.Equal(2, service.Count);
        Assert.Equal("crane", service.Words.First());
    }

    /// <summary>Classic-Mac line endings (lone CR) must not merge two words into one junk line.</summary>
    [Fact]
    public void Load_LoneCarriageReturns_SplitLikeLineBreaks()
    {
        var path = Path.Combine(_dir.Path, "cr.txt");
        File.WriteAllText(path, "crane\rlaser\r");

        var service = new DictionaryService(path);

        Assert.Equal(2, service.Count);
        Assert.Equal(new[] { "crane", "laser" }, service.Words);
    }

    /// <summary>
    /// The Step 19 game-grade contract for the shipped default dictionary
    /// (<c>data/words-game.txt</c>), as raised by Step 26: the en_full frequency
    /// source grows the list to 60k–100k words, still loaded word-for-word (every
    /// committed line is a distinct valid word), with the popular keepers in and
    /// the proper names out.
    /// </summary>
    [Fact]
    public void Load_CommittedGameList_MatchesFileAndGameGradeContract()
    {
        var path = FindRepoFile(Path.Combine("data", "words-game.txt"));

        var service = new DictionaryService(path);

        var lines = File.ReadLines(path).Select(l => l.Trim()).ToList();
        Assert.InRange(service.Count, 60_000, 100_000);
        Assert.Equal(lines.Count, service.Count);             // every line loads, none dedupe away
        Assert.Equal(lines.ToHashSet(), service.Words.ToHashSet());

        var words = service.Words.ToHashSet();
        foreach (var keeper in new[] { "tiara", "laser", "crane", "tools", "stone" })
            Assert.Contains(keeper, words);
        foreach (var name in new[] { "ohio", "texas", "london", "paris", "john", "mary" })
            Assert.DoesNotContain(name, words);
    }

    /// <summary>Finds a repo file by walking up from the test output directory.</summary>
    private static string FindRepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new InvalidOperationException($"Could not locate '{relative}' above {AppContext.BaseDirectory}");
    }
}
