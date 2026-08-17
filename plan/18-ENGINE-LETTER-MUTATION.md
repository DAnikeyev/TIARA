# Step 18 — Letter Mutation Mechanic (one tile changed per wave)

**Depends on:** Step 17 (the cap makes the new mechanic provably safe). **Goal:** after every solution wave (initial or combo), the board "ages": one random tile whose letter occurs more than twice on the board changes to a different random letter.

## Tasks

1. **Engine mechanic** (in `GameEngine.RunCascade`, after `SpawnTiles` of each wave):
   - Count letter occurrences on the board; consider only letters with **count > 2**.
   - Pick one such letter at random, then one random tile carrying it; change that tile's letter to a **different** random letter drawn from `Config.Letters` (redraw while equal — the alphabet may be a single letter, in which case skip the mutation entirely).
   - Emit a new event `TileMutated(int TileId, char OldLetter, char NewLetter, TilePos Pos) : IEngineEvent` right after `TilesSpawned`.
   - The mutated cell joins the next wave's anchors (its letter changed — it can form new words), feeding the capped cascade.
   - If no letter has count > 2 (or the alphabet is single-letter), no mutation and no event — never fail the move.
   - Uses the engine's `IRandom` → fully deterministic under a seed.
2. **Docs**: update `docs/TECHNICAL_PLAN.md` (Core design — note the mechanic + event) and the HowToPlay dialog ("After every wave, one tile whose letter appears more than twice mutates to a new letter — boards keep evolving").
3. **UI**: `AnimationPlayer` handles `TileMutated` — reuse the shuffle letter flourish (`SetLetterWithFlourish`) plus a brief soft flash so the change is visible; skip/cancel-safe like every effect; no score/popup involved (a tiny `E→R` mini-popup is optional — only if it stays clean).
4. **Tile identity note**: mutation replaces the `Tile` record in the cell but keeps the tile **Id** (like a shuffle's in-place letter change), so the UI animates the same visual. Verify `Board` semantics allow this cleanly (indexer set with `new Tile(existingId, newLetter)`).

## Tests (>= 5 new; all existing stay green)

- After a wave with a mutation event: the old letter had count > 2 in the pre-mutation board; exactly one tile changed; new letter ∈ `Config.Letters` and ≠ old.
- Exactly one `TileMutated` per wave that had words; none when no letter exceeds count 2 (craftable board).
- Single-letter alphabet (`Letters="AA"`) → no mutation, no event, move still succeeds.
- Determinism: same seed → identical event logs (incl. mutations).
- Mutation feeding the cascade: crafted case where the mutation itself completes a word → next `WaveStarted` follows (combo grows), still capped by `MaxComboWaves`.
- Full regression (200×50) still green — the board invariant "letters ∈ alphabet" must hold with mutations on.

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → all green.
- Headless harness (temporary, outside repo, deleted after; STA dispatcher + shown window): play seeded real moves — `TileMutated` events play as flourishes, final visuals match the engine board (letters included), skip mid-flourish safe, word-list/stats unaffected.
- Manual (human, later): watch a tile visibly change letter after a wave.

Commit: `step 18: letter mutation mechanic` — phase 3 complete.
