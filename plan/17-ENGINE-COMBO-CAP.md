# Step 17 — Infinite-Loop Prevention: Combo Cap (10 max)

**Depends on:** Step 16. **Goal:** cascades can never run forever — the engine caps combo waves at a configurable maximum (default 10).

## Tasks

1. **Config**: `GameConfig.MaxComboWaves = 10` (new property, camelCase `maxComboWaves` in JSON; missing member → default via ConfigStore's defaults merge). `Validate()`: must be ≥ 1 (upper bound sanity ~1000). Update `data/gameconfig.default.json` with the field. Settings dialog gains a numeric field (1–1000) so it stays "all parameters editable".
2. **Engine** (`RunCascade`): stop starting new waves once `MaxComboWaves` combo waves (waves beyond the first) have played — i.e. total waves ≤ `1 + MaxComboWaves`, `ComboDepth` ≤ `MaxComboWaves`. The final board is simply whatever the last completed wave produced. Update `GameEngine`/`MoveResult` docs to state the cap; the event log ends with `MoveFinished` as usual.
3. **HowToPlay** text gains one line: "Chains are capped at 10 combo waves."
4. **Update `docs/TECHNICAL_PLAN.md`** ("Combo loop" section) in the same commit — design change per the repo convention.

## Tests (>= 3 new; all 96 existing stay green)

- Pathological config (e.g. `Letters="AAAA…"`, `MinWordLength=3`, small board, seeded) that previously cascaded forever now terminates: `ComboDepth == MaxComboWaves`, `MoveFinished` present, board invariants hold (N² tiles, letters ∈ alphabet).
- Cap is honored exactly: count `WaveStarted` events in the log == `min(naturalWaves, 1 + MaxComboWaves)`.
- Custom cap (e.g. `MaxComboWaves=2`) respected; default is 10 when JSON omits the field.
- The 200-board × 50-swap regression still passes (normal boards rarely reach the cap).

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → all green (96 + ≥ 3).
- Headless harness (temporary, outside repo, deleted after): a real seeded game whose shuffle auto-clear triggers deep cascades completes; no move's playback exceeds the cap; UI unaffected otherwise.
- Manual (human, later): nothing visible unless a cascade hits 10 waves (combo indicator stops at ×11).

Commit: `step 17: combo cap`
