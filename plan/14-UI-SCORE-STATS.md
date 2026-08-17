# Step 14 — High Score & Round Stats

**Depends on:** Step 13. **Goal:** the round has stakes and a memory — best score persists across sessions, and the round summarizes what happened.

## Tasks

1. **`ScoreStore`** (app side, `src/Tiara.App/ScoreStore.cs`): persist high score to `%AppData%/Tiara/highscore.json` — shape `{ "highScore": 1234 }` plus optionally `"bestCombo"`, `"longestWord"`; API: `Load()` (missing/corrupt file → defaults, never throws), `Save(HighScoreEntry)`. Corrupt-file resilience is required (tests).
2. **High score wiring**: update on every `MoveFinished` (and shuffle finishes) when the current score exceeds the stored best — write-through to disk (small file; write-on-change is fine, but coalesce: at most one write per finished move). Status bar shows `Best: N`; new best gets a one-time "New best!" popup/flash (reuse Step 11 popup machinery). `Game` menu gains **Reset High Score** (with a confirm MessageBox).
3. **Round stats panel**: the words panel header/summary shows this round's totals — words found, best combo (×N), longest word (text + length), moves. Reset on restart/settings-apply (except Best, which is global). Data sources: existing `WordFormed`/`WaveChanged`/`MoveFinished` events + the Step 12 move counter — no Core changes.
4. Round-end "board dead" moment: when `UpdateNoMovesHint` detects a dead board, show the round summary prominently (e.g. the popup banner: "No moves left — round over. Score N, best combo ×K, longest WORD") — informative, dismissible by restarting/shuffling.

## Constraints

- Tiara.Core unchanged.
- `%AppData%` paths via the existing `AppConfigLoader` conventions (same Tiara folder as config).

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → all green.
- Headless harness (temporary, outside repo): ScoreStore save/load/round-trip, corrupt JSON → defaults, reset clears; simulated moves raising the score update the stored best exactly once per move and the status text; round stats accumulate correctly across a scripted session (2 successful moves + 1 combo + shuffle) and reset on restart while Best survives.
- Manual (human, later): Best label, new-best flash, summary on dead board, Reset High Score flow.

Commit: `step 14: high score & round stats` — phase 2 complete.
