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
}
