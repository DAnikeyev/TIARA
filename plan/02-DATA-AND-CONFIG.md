# Step 02 — Dictionary Data, Config, and Trie

**Depends on:** Step 01. **Goal:** word lists in `data/`, `GameConfig` with JSON load/save, and the prefix `Trie`.

## Tasks

1. **Dictionary files** (committed to repo):
   - `data/words-full.txt`: a standard English word list, one lowercase word per line (source: SCOWL `english-words` 60 or `dwyl/english-words` `words_alpha.txt`; download during this step and commit it).
   - `data/words-10k.txt`: derived top-10k list — take the ~10k most frequent English words (e.g., `first20hours/google-10000-english` `google-10000-english-usa.txt`), filter to words containing only `a–z`, **and** present in `words-full.txt`. Commit the result.
   - `tools/make-wordlist.ps1` (or `.sh`): script that regenerates `words-10k.txt` from the two sources so the user can change the trie size. Document usage in a comment.
2. **`GameConfig`** (`src/Tiara.Core/GameConfig.cs`):
   ```csharp
   public sealed record GameConfig {
       public int BoardSize = 8;
       public string Letters = "EEEEAAAIIOTNNSSRR"; // weighted alphabet
       public int MinWordLength = 5;
       public string WordListPath = "data/words-10k.txt";
       public int? Seed;
       public int SpawnAttempts = 60;
       public AnimationTimings AnimationMs = new();
   }
   public sealed record AnimationTimings { int Swap = 180; int Remove = 220; int Fall = 260; int Spawn = 200; }
   ```
   - `ConfigStore.Load(path)` / `Save(path)` using `System.Text.Json` (source-generator or reflection default is fine). Missing file → defaults. Unknown letters uppercase-normalized; invalid values throw `ConfigException` with a clear message.
   - `Validate()` checks: BoardSize in [3,20], Letters non-empty, MinWordLength in [3, BoardSize*2].
3. **`Trie`** (`src/Tiara.Core/Trie.cs`):
   - `Build(IEnumerable<string> words)` → prunes to unique words.
   - `bool TryWalk(TrieNode node, char c, out TrieNode next)`; `TrieNode { bool IsWord; string? Word; }`.
   - `IReadOnlyCollection<string> Words` exposure for tests.
4. **`DictionaryService`**: loads a word file (normalizes: trim, lowercase, skip non a–z), builds a `Trie`, exposes `Trie Root` and `int Count`.
5. **Tests** (`Tiara.Tests`):
   - Config: round-trip save/load; defaults on missing file; validation errors.
   - Trie: build from small list; walk hits terminal for real words, fails for absent words and dead prefixes (e.g., words "cat","car" → walking 'x' fails, "caq" fails).
   - DictionaryService: load an embedded temp file, correct count, non-alpha lines skipped.

## Checkpoint

```
dotnet test   # → all tests pass, includes >= 6 new tests
```
`git ls-files data/` shows both word files committed; `wc -l data/words-10k.txt` ≈ 10,000 (±500).

Commit: `step 02: data, config, trie`
