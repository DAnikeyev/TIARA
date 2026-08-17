namespace Tiara.Core;

/// <summary>
/// A node in the prefix trie. Terminal nodes (<see cref="IsWord"/>) carry the full word
/// so the word finder never has to reassemble strings from the path.
/// </summary>
/// <remarks>
/// Children live in parallel <see cref="Keys"/>/<see cref="Kids"/> arrays scanned
/// linearly (Step 21): child counts are tiny — a handful for deep nodes, at most 26 at
/// the root — so the scan costs a few comparisons where a
/// <c>Dictionary&lt;char,TrieNode&gt;</c> charged an allocation per node and a hash
/// lookup per walk. Leaf nodes (about half of a full dictionary's trie) keep the empty
/// arrays and allocate nothing.
/// </remarks>
public sealed class TrieNode
{
    internal char[] Keys = Array.Empty<char>();
    internal TrieNode[] Kids = Array.Empty<TrieNode>();

    /// <summary>Used slots of <see cref="Keys"/>/<see cref="Kids"/>.</summary>
    internal int ChildCount;

    /// <summary>True when the path to this node spells a dictionary word.</summary>
    public bool IsWord { get; internal set; }

    /// <summary>The word ending at this node; <c>null</c> for non-terminal nodes.</summary>
    public string? Word { get; internal set; }

    /// <summary>The child along <paramref name="c"/>, or null when there is none.</summary>
    internal TrieNode? Child(char c)
    {
        for (var i = 0; i < ChildCount; i++)
        {
            if (Keys[i] == c)
                return Kids[i];
        }

        return null;
    }

    /// <summary>The child along <paramref name="c"/>, created (and stored) when there is none yet.</summary>
    internal TrieNode ChildOrAdd(char c)
    {
        var child = Child(c);
        if (child is not null)
            return child;

        if (ChildCount == Keys.Length)
        {
            var grown = Math.Max(2, Keys.Length * 2);
            Array.Resize(ref Keys, grown);
            Array.Resize(ref Kids, grown);
        }

        Keys[ChildCount] = c;
        return Kids[ChildCount++] = new TrieNode();
    }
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
            if (string.IsNullOrEmpty(raw))
                continue;

            // The fast path (Step 21): an already lower-case a–z word — the overwhelming
            // case for a clean word file — is stored as-is, no lowered copy allocated;
            // anything else falls back to the invariant-culture lowering exactly as before.
            var word = raw;
            foreach (var ch in word)
            {
                if (ch is < 'a' or > 'z')
                {
                    word = raw.ToLowerInvariant();
                    break;
                }
            }

            if (!seen.Add(word))
                continue;

            unique.Add(word);
            maxDepth = Math.Max(maxDepth, word.Length);

            var node = root;
            foreach (var ch in word)
                node = node.ChildOrAdd(ch);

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

        // Board letters are always A–Z (config validation), so the ASCII fast path
        // covers every walk the finder makes; anything else lowers exactly as before.
        if (c is >= 'A' and <= 'Z')
            c = (char)(c + 32);
        else if (c is < 'a' or > 'z')
            c = char.ToLowerInvariant(c);

        next = node.Child(c);
        return next is not null;
    }
}
