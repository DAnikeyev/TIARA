# Step 08 — Settings Window & Final Polish

**Depends on:** Step 07. **Goal:** user-editable config UI, persistence, and prototype-hardening passes.

## Tasks

1. **`SettingsWindow`** — modal dialog with fields bound to an editable copy of `GameConfig`:
   - Board size (numeric 3–20), Min word length (3–10), Letters (weighted alphabet text box, validated non-empty a–z),
   - Word list path (text box + Browse → OpenFileDialog filtered to .txt),
   - Seed (blank = random; integer otherwise), Spawn attempts, animation timings (4 numeric fields).
   - `OK` → validate via `GameConfig.Validate()`; invalid → show inline red message, don't close. `Cancel` → discard.
2. **Applying settings**: after OK — save to `%AppData%/Tiara/config.json`, rebuild engine (new trie if word list changed, new board size → full re-render), start a fresh game. A restart confirmation is NOT needed for the prototype — always restart the round.
3. **Polish pass**:
   - Title bar shows current word-list size ("10,000 words").
   - Board initial generation guaranteed solvable (engine's `HasAnyValidSwap` retry from Step 05 — verify it's wired into UI restart path; add a subtle "no moves — press Shuffle" hint if a live board ever reaches zero valid swaps, checked after each `MoveFinished`).
   - Keyboard: R = Restart, S = Shuffle (document in a small footer hint).
   - Empty-word-list or missing-file errors surfaced as a MessageBox, not a crash.
4. **Final regression**: `dotnet test` full suite green; run the manual scripts from Steps 06–07 once more after the refactor.

## Checkpoint (manual test script)

1. Settings → change board size to 6 → OK → new 6×6 board, window resized.
2. Change min word length to 3 → short words now count (verify a 3–4 letter match).
3. Change letters to `"AAB"` → board becomes almost all A's.
4. Point word list at `data/words-full.txt` → title shows a much larger count; words only in the full list now valid.
5. Set seed to 42, restart twice → identical boards.
6. Enter invalid config (board size 0) → blocked with message, dialog stays open.
7. Delete/rename the word file → app shows an error dialog, doesn't crash.
8. `dotnet build && dotnet test` → green.

Commit: `step 08: settings & polish` — prototype complete.
