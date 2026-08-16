namespace Tiara.Core;

/// <summary>
/// Loads a word-list file and builds the search trie from it.
/// Normalization per line: trim, lower-case, skip empty lines and any line
/// containing characters outside a–z (this also drops trailing CR from CRLF files).
/// </summary>
public sealed class DictionaryService
{
    /// <summary>The trie built from the loaded file.</summary>
    public Trie Trie { get; }

    /// <summary>The trie's root node (convenience for <see cref="Trie.Root"/>).</summary>
    public TrieNode Root => Trie.Root;

    /// <summary>Number of unique valid words loaded.</summary>
    public int Count => Trie.Count;

    /// <summary>The unique valid words loaded (convenience for <see cref="Trie.Words"/>).</summary>
    public IReadOnlyCollection<string> Words => Trie.Words;

    public DictionaryService(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        Trie = Trie.Build(ReadWords(path));
    }

    private static IEnumerable<string> ReadWords(string path)
    {
        foreach (var line in File.ReadLines(path))
        {
            var word = line.Trim().ToLowerInvariant();
            if (word.Length == 0)
                continue;

            var valid = true;
            foreach (var ch in word)
            {
                if (ch < 'a' || ch > 'z')
                {
                    valid = false;
                    break;
                }
            }

            if (valid)
                yield return word;
        }
    }
}
