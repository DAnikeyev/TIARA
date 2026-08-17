# Step 21 — Scenario Hardening & Performance Pass

**Depends on:** Step 20. **Goal:** drive the app through hostile and extreme scenarios, fix every crash found, profile the hot paths, and fix the measured bottlenecks — with before/after numbers.

## Tasks

1. **Scenario matrix** (headless harnesses where possible, temporary & outside the repo; each crash found → fix + regression test in Tiara.Tests when the bug is in Core):
   - Configs: board 3×3 and 19–20×20; minWordLength 3 and near-max; letters "AAAA...", rare-consonant strings ("QXZJZQ..."), single-letter alphabet; dictionaries game/10k/full; seed pinned & random; spawnAttempts 1; maxComboWaves 1 and 1000.
   - Sessions: 1000-move seeded soak; shuffle storms (rapid shuffle ×50); rapid skip-clicks mid-animation; settings churn mid-move (recompose during playback); dead-board moments; corrupted `config.json` / `highscore.json` / `uistate.json`; missing word file at startup AND at settings-apply; empty word list file; word file with junk lines/CRLF/BOM.
   - UI-thread hygiene: verify no deadlock/leak growth across the soak (tile view count bounded, popup count zero at rest).
2. **Profiling** (a small benchmark harness — `tools/Tiara.Bench` console project or a script; BenchmarkDotNet optional, Stopwatch acceptable — committed as a tool, results reported):
   - DictionaryService build (game + full lists); WordFinder all-112-swaps (game + full); full TrySwap incl. cascade; `FindAnyValidSwap`; `BoardControl.TileAt` hot path during playback; RenderBoard N=8 and N=20; one animated move wall-clock at default timings.
3. **Fix measured bottlenecks** (expected candidates — verify with numbers before/after): `TileAt` linear scan per lookup (→ cell-indexed map maintained by BoardControl/AnimationPlayer); WordFinder enumerating every board cell as a path start (→ bound starts near anchors while keeping the "path contains anchor" contract — correctness tests are the guard); trie child dictionaries (→ arrays/span lookup); DictionaryService line reading (→ streaming + capacity). Only fixes with a measured win and no behavior change (all tests stay green; add tests where logic moved).
4. Report: scenario results table (pass/fixed), profile numbers before → after, anything intentionally left slow and why.

## Constraints

- Gameplay behavior unchanged unless a scenario exposes a bug (bug fixes get tests).
- `dotnet test` green throughout; final count reported.

## Checkpoint

- `dotnet build` green; `dotnet test` all green (new regression tests included).
- Scenario matrix: zero unfixed crashes (list each found bug + fix + test).
- Benchmark numbers before/after committed in the step's progress entry (not just the chat).

Commit: `step 21: scenario hardening & profiling`
