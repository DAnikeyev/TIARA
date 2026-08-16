# TIARA — Implementation Progress Log

Orchestration log for completing `docs/TECHNICAL_PLAN.md` step by step.
Each step is executed by an independent subagent following its `plan/NN-*.md` file,
then verified (checkpoint commands re-run by the orchestrator) and logged here.

| Step | Plan file | Deliverable | Status | Commit |
|------|-----------|-------------|--------|--------|
| 01 | `01-SOLUTION-SKELETON.md` | Solution, 3 projects, CI-runnable build | ✅ done | `27e1d8d` |
| 02 | `02-DATA-AND-CONFIG.md` | Word lists, `GameConfig`, `ConfigStore`, `Trie` | ⚠️ done with notes | `cc4da82` |
| 03 | `03-BOARD-AND-SWAP.md` | `Board`, `Tile`, swap/revert, seeded generation | ✅ done | `efca73b` |
| 04 | `04-WORD-FINDER.md` | `WordFinder` (1- & 2-segment paths, trie-pruned) | ✅ done | `93eb5f1` |
| 05 | `05-ENGINE-CASCADE.md` | `GameEngine`: remove/fall/spawn/combo events | ⬜ pending | — |
| 06 | `06-UI-SHELL.md` | WPF window, board rendering, static board | ⬜ pending | — |
| 07 | `07-ANIMATIONS.md` | Swap, revert, remove, fall, spawn animations | ⬜ pending | — |
| 08 | `08-SETTINGS-POLISH.md` | Settings window, config persistence, polish | ⬜ pending | — |

Legend: ⬜ pending · 🔄 in progress · ✅ done (checkpoint verified) · ⚠️ done with notes

## Log entries

### Step 01 — solution skeleton (commit `27e1d8d`)
- Created `Tiara.sln` with `src/Tiara.Core` (net8.0 classlib), `src/Tiara.App` (net8.0-windows WPF, refs Core), `src/Tiara.Tests` (xUnit, refs Core); placeholder `VersionInfo`, MainWindow titled "TIARA", `Skeleton_Test`; `data/` + `tools/` with `.gitkeep`; README build/run section.
- Checkpoint verified by orchestrator: `dotnet build Tiara.sln` → 0 warnings, 0 errors; `dotnet test` → 1/1 passed.
- Notes: added repo-root `NuGet.config` (clears a broken machine-level source, pins nuget.org); classic `.sln` format enforced (SDK 10 defaults to `.slnx`); no `global.json` needed.

### Step 02 — data, config, trie (commit `cc4da82`)
- `data/words-full.txt` (370,105 lines, dwyl words_alpha) and `data/words-10k.txt` (9,344 lines, google-10000-usa ∩ full list) committed; `tools/make-wordlist.ps1` regenerates the 10k list byte-identically; `data/gameconfig.default.json` matches defaults (test-verified).
- `GameConfig`/`AnimationTimings` records + `Validate()` + `ConfigException`; `ConfigStore` Load/Save via System.Text.Json (missing file → defaults); `Trie` (dedupe, TryWalk, Count, MaxDepth, Words); `DictionaryService` (normalize/skip non a–z).
- Checkpoint verified by orchestrator: `dotnet test` → 28/28 passed; word counts and `git ls-files data/` confirmed.
- Notes: 10k list is 9,344 lines — 656 google-10000 entries (ebay, dvd, …) are absent from words_alpha; filter logic verified correct. `ConfigStore` placed in Tiara.Core (step task + tests require it there; stays UI-free). Trie lowercases input; TryWalk is case-insensitive so the finder can walk uppercase board letters directly.

### Step 03 — board, swap, generation (commit `efca73b`)
- `Tile` record (Id + Letter); `Board` (indexer, Cells, NextTileId, CanSwap, Swap/RevertSwap, Clone, EqualsContent); `IRandom` + `StandardRandom`; `BoardGenerator.Generate` (weighted letters, ids 0..N²-1) and `Shuffle` (Fisher–Yates, keeps multiset/ids).
- Checkpoint verified by orchestrator: `dotnet test` → 63/63 passed (35 new).
- Notes: content equality via `EqualsContent(Board)` (mutable container keeps reference Equals); weighted sampling = uniform roll over the Letters string; `Generate` validates config first; board indexer exposes a setter for later gravity/spawn steps.

### Step 04 — word finder (commit `93eb5f1`)
- `WordFinder(Trie)` with `FindWords(Board, anchors, minLength)`; 8-direction DFS with trie pruning at every step, one optional bend, path length capped at `Trie.MaxDepth`, anchor-hit counter keeps only words whose path contains an anchor. 14 new tests incl. straight/vertical/diagonal words, L-shape accepted / double-bend rejected, mid-extension endings, anchor-mid-word, Q-board pruning, and a perf smoke test (112 adjacent-swap anchor searches on a random 8×8 with the 10k trie: ~123 ms incl. dictionary load, budget 500 ms).
- Checkpoint verified by orchestrator: `dotnet test` → 77/77 passed.
- Notes: each word+path is generated exactly once by construction (start cell + step directions determine the path), so no explicit dedup set is needed; finder is reentrant (DFS state in a nested Search class).
