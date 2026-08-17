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

    // ---- Step 21: sparse-array children (fan-out, growth, fast-path lowering) ----

    /// <summary>
    /// One node holding the full alphabet (26 children — past every growth step of
    /// the sparse-array representation) must still answer every walk.
    /// </summary>
    [Fact]
    public void Build_FullAlphabetFanOut_AllChildrenReachable()
    {
        var oneLetterWords = Enumerable.Range(0, 26).Select(i => ((char)('a' + i)).ToString());
        var extended = oneLetterWords.Concat(new[] { "fox", "box", "zoo", "queue" });
        var trie = Trie.Build(extended);

        Assert.Equal(30, trie.Count);
        foreach (var letter in oneLetterWords)
            Assert.True(trie.TryWalk(trie.Root, letter[0], out _), $"root child '{letter[0]}'");

        // Deep through wide nodes: q → u → e → u → e.
        Assert.True(Walk(trie, "queue").IsWord);
    }

    /// <summary>
    /// Sibling growth: several words sharing a prefix force one node's child array
    /// to grow repeatedly; every sibling stays reachable and the count is exact.
    /// </summary>
    [Fact]
    public void Build_ManySiblingsBeyondInitialCapacity_AllReachable()
    {
        var words = Enumerable.Range(0, 12).Select(i => $"car{(char)('a' + i)}").ToArray();
        var trie = Trie.Build(words);

        Assert.Equal(12, trie.Count);
        foreach (var word in words)
            Assert.True(Walk(trie, word).IsWord, $"word '{word}'");
    }

    /// <summary>
    /// The no-copy fast path (already lower-case input reuses the instance) must
    /// dedupe identically against the lowered copy of the same word.
    /// </summary>
    [Fact]
    public void Build_LowercaseFastPath_DedupesAgainstLoweredCopies()
    {
        var trie = Trie.Build(new[] { "crane", "CRANE", "Crane", "cranes", "CRANES" });

        Assert.Equal(2, trie.Count);
        Assert.Equal(new[] { "crane", "cranes" }, trie.Words);
    }

    /// <summary>
    /// The ASCII fast path in <see cref="Trie.TryWalk"/> must lower exactly like the
    /// invariant culture for every letter the board can carry (A–Z).
    /// </summary>
    [Theory]
    [InlineData('A', 'a')]
    [InlineData('M', 'm')]
    [InlineData('Z', 'z')]
    public void Walk_UpperCaseLetter_MatchesLowerCaseChild(char upper, char lower)
    {
        var trie = Trie.Build(new[] { lower.ToString() });

        Assert.True(trie.TryWalk(trie.Root, upper, out var byUpper));
        Assert.True(trie.TryWalk(trie.Root, lower, out var byLower));
        Assert.Same(byUpper, byLower);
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
