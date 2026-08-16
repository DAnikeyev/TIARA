namespace Tiara.Core;

/// <summary>
/// A node in the prefix trie. Terminal nodes (<see cref="IsWord"/>) carry the full word
/// so the word finder never has to reassemble strings from the path.
/// </summary>
public sealed class TrieNode
{
    internal readonly Dictionary<char, TrieNode> Children = new();

    /// <summary>True when the path to this node spells a dictionary word.</summary>
    public bool IsWord { get; internal set; }

    /// <summary>The word ending at this node; <c>null</c> for non-terminal nodes.</summary>
    public string? Word { get; internal set; }
}

/// <summary>
/// Lowercase prefix trie over the dictionary. Words are stored lower-cased and
/// de-duplicated; <see cref="TryWalk"/> is case-insensitive so the UI's upper-case
/// board letters can walk the trie built from a lower-case word file directly.
/// </summary>
public sealed class Trie
{
    /// <summary>Entry node; the empty prefix. Never null, even for an empty trie.</summary>
    public TrieNode Root { get; }

    /// <summary>Number of unique words in the trie.</summary>
    public int Count => Words.Count;

    /// <summary>Length of the longest stored word (0 for an empty trie); the search can prune any path longer than this.</summary>
    public int MaxDepth { get; }

    /// <summary>The unique stored words, in first-insertion order.</summary>
    public IReadOnlyCollection<string> Words { get; }

    private Trie(TrieNode root, IReadOnlyCollection<string> words, int maxDepth)
    {
        Root = root;
        Words = words;
        MaxDepth = maxDepth;
    }

    /// <summary>
    /// Builds a trie from <paramref name="words"/>. Words are lower-cased and
    /// de-duplicated (case-insensitively); null/empty entries are skipped.
    /// </summary>
    public static Trie Build(IEnumerable<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        var root = new TrieNode();
        var unique = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var maxDepth = 0;

        foreach (var raw in words)
        {
            var word = raw?.ToLowerInvariant();
            if (string.IsNullOrEmpty(word) || !seen.Add(word))
                continue;

            unique.Add(word);
            maxDepth = Math.Max(maxDepth, word.Length);

            var node = root;
            foreach (var ch in word)
            {
                if (!node.Children.TryGetValue(ch, out var next))
                {
                    next = new TrieNode();
                    node.Children.Add(ch, next);
                }

                node = next;
            }

            node.IsWord = true;
            node.Word = word;
        }

        return new Trie(root, unique, maxDepth);
    }

    /// <summary>
    /// Attempts to move from <paramref name="node"/> along edge <paramref name="c"/>
    /// (case-insensitive). Returns false — and <paramref name="next"/> is null — when
    /// the resulting prefix is not in the dictionary (dead prefix, prune the search).
    /// </summary>
    public bool TryWalk(TrieNode node, char c, out TrieNode? next)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Children.TryGetValue(char.ToLowerInvariant(c), out next!);
    }
}
