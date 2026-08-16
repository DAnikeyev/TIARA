# Step 04 — Word Finder (1- & 2-segment line paths, trie-pruned)

**Depends on:** Step 03 (Board) and Step 02 (Trie). **Goal:** find all dictionary words formable along straight or one-bend contiguous paths, optimized with the prefix trie and anchored to changed cells.

## Tasks

1. **`WordFinder`** (`src/Tiara.Core/WordFinder.cs`):
   - `WordFinder(Trie trie)`.
   - `IReadOnlyList<FoundWord> FindWords(Board board, IReadOnlyList<(int r,int c)> anchors, int minLength)`.
   - `FoundWord { string Word; List<(int r,int c)> Path; }` — path in reading order (start → end).
2. **Algorithm** (see `docs/TECHNICAL_PLAN.md`):
   - 8 directions; `DR/DC` arrays.
   - DFS from each anchor in each direction; at every step walk the trie — if the child node doesn't exist, prune (do not recurse).
   - Two modes from the anchor cell: (a) anchor is the path **start** — extend forward, allow one bend; (b) anchor is mid-path — also run the same DFS **backwards** from the anchor (equivalent to: for every cell on a straight/bent line through the anchor, the anchor must lie on the path). Simplest correct formulation: enumerate all start cells and directions on the board but **only keep words whose path contains an anchor**; prune cheaply by bounding path length (max length = longest word in trie) and trie walks. With N=8 this is at most 64 starts × 8 dirs × bounded length × 8 bend dirs — trivial cost.
   - Record a word when the trie node `IsWord`, path length ≥ `minLength`, and the path contains an anchor. Include the full path even if the word ends mid-extension (do not require maximal run).
   - **Dedup**: identical word found via different paths → keep both only if paths differ; identical paths impossible. Same word+same path set reported once.
3. **Optimization guard**: track `Trie.MaxDepth` (longest word) and never extend a path beyond it.
4. **Tests** (construct boards manually from strings for readability, e.g. a helper `Board FromRows(string[] rows, Trie)`):
   - Straight horizontal word present ("CRANE" in a row, trie built from {"crane", ...}) → found, correct path.
   - Vertical and both diagonal directions found.
   - 2-segment L-shape: word bending 90° once → found; bending twice → NOT found.
   - Word not in trie → not found.
   - Word shorter than `minLength` → not found.
   - Anchor restriction: word on the board far from the anchor → not returned.
   - Pruning correctness: board full of 'Q's with trie without any q-words returns instantly and empty.
   - Anchor in the middle of the word (anchor is 3rd letter) → found (backwards extension case).

## Checkpoint

```
dotnet test   # → all tests pass, >= 8 new word-finder tests
```
Also add a quick perf smoke test: random 8×8 board, trie from `data/words-10k.txt`, all 112 adjacent-swap anchors — completes in < 500 ms (`Stopwatch` assert with generous margin, mark as Fact not Theory).

Commit: `step 04: word finder`
