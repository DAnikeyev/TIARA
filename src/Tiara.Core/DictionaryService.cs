using System.Text;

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

    /// <summary>
    /// Streams the word list one line at a time (Step 21: a 64 KiB buffer through a
    /// bare <see cref="StreamReader"/> instead of the enumerator machinery, and no
    /// allocations for the lines that do not survive). Each line is classified in
    /// place — trim bounds plus an a–z/A–Z validity scan — before anything is
    /// allocated: the common case of an already-trimmed lower-case line reuses the
    /// reader's own string, trimmed lines slice once, and only mixed-case lines pay
    /// for a lowered copy. Junk lines cost no allocation at all.
    /// </summary>
    private static IEnumerable<string> ReadWords(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true,
            bufferSize: 1 << 16);
        while (reader.ReadLine() is { } line)
        {
            // Trim bounds without allocating (ReadLine already ate the line break —
            // CR, LF or CRLF alike).
            var start = 0;
            var end = line.Length - 1;
            while (start <= end && char.IsWhiteSpace(line[start]))
                start++;
            while (end >= start && char.IsWhiteSpace(line[end]))
                end--;
            if (start > end)
                continue;

            // Validity and case in one scan: a–z passes as-is, A–Z passes but needs
            // lowering, anything else invalidates the line.
            var needsLowering = false;
            var valid = true;
            for (var i = start; i <= end; i++)
            {
                var ch = line[i];
                if (ch is >= 'a' and <= 'z')
                    continue;

                if (ch is >= 'A' and <= 'Z')
                {
                    needsLowering = true;
                    continue;
                }

                valid = false;
                break;
            }

            if (!valid)
                continue;

            if (!needsLowering)
                yield return start == 0 && end == line.Length - 1 ? line : line.Substring(start, end - start + 1);
            else
                yield return line.Substring(start, end - start + 1).ToLowerInvariant();
        }
    }
}
