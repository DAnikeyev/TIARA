using Tiara.Core;

namespace Tiara.Tests;

public class TrieTests
{
    [Fact]
    public void Build_DedupesAndCountsUniqueWords()
    {
        var trie = Trie.Build(new[] { "cat", "car", "cat", "CAT", "card" });

        Assert.Equal(3, trie.Count);
        Assert.Equal(new[] { "cat", "car", "card" }, trie.Words);
    }

    [Fact]
    public void Walk_SpellingAStoredWord_EndsAtTerminalNode()
    {
        var trie = Trie.Build(new[] { "cat", "car" });

        var node = Walk(trie, "cat");
        Assert.True(node.IsWord);
        Assert.Equal("cat", node.Word);

        node = Walk(trie, "car");
        Assert.True(node.IsWord);
        Assert.Equal("car", node.Word);
    }

    [Fact]
    public void Walk_AbsentFirstLetter_Fails()
    {
        var trie = Trie.Build(new[] { "cat", "car" });

        Assert.False(trie.TryWalk(trie.Root, 'x', out _));
    }

    [Fact]
    public void Walk_DeadPrefix_Fails()
    {
        var trie = Trie.Build(new[] { "cat", "car" });

        Assert.True(trie.TryWalk(trie.Root, 'c', out var c));
        Assert.True(trie.TryWalk(c!, 'a', out var ca));
        Assert.False(trie.TryWalk(ca!, 'q', out _)); // "caq…" cannot lead to any stored word
    }

    [Fact]
    public void Walk_IntermediatePrefix_IsNotTerminal()
    {
        var trie = Trie.Build(new[] { "cat", "car" });

        Assert.True(trie.TryWalk(trie.Root, 'c', out var c));
        Assert.True(trie.TryWalk(c!, 'a', out var ca));

        var prefix = ca!;
        Assert.False(prefix.IsWord); // "ca" is a live prefix but not a word
        Assert.Null(prefix.Word);
    }

    [Fact]
    public void Walk_IsCaseInsensitive()
    {
        var trie = Trie.Build(new[] { "cat" });

        var node = Walk(trie, "CAT");
        Assert.True(node.IsWord);
        Assert.Equal("cat", node.Word);
    }

    [Fact]
    public void Build_EmptyInput_YieldsEmptyTrie()
    {
        var trie = Trie.Build(Array.Empty<string>());

        Assert.NotNull(trie.Root);
        Assert.Equal(0, trie.Count);
        Assert.Equal(0, trie.MaxDepth);
        Assert.Empty(trie.Words);
        Assert.False(trie.TryWalk(trie.Root, 'a', out _));
    }

    [Fact]
    public void MaxDepth_IsLongestWordLength()
    {
        var trie = Trie.Build(new[] { "cat", "car", "cards" });

        Assert.Equal(5, trie.MaxDepth);
    }

    private static TrieNode Walk(Trie trie, string word)
    {
        var node = trie.Root;
        foreach (var ch in word)
        {
            Assert.True(trie.TryWalk(node, ch, out var next), $"walking '{ch}' of \"{word}\"");
            node = next!;
        }

        return node;
    }
}
