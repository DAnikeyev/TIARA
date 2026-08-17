# Step 12 — Selection Affordance, Hint & Move Counter

**Depends on:** Step 11. **Goal:** help the player see legal moves — adjacent-swap affordances when a tile is selected, a Hint command that flashes a valid swap, and a move counter.

## Tasks

1. **Core: `GameEngine.FindAnyValidSwap()`** returning `((int Row, int Col) A, (int Row, int Col) B)?` — the first adjacent pair whose swap forms a word (reuse the `WouldCreateWord` brute force; deterministic order: row-major, right then down neighbor). Null when the board is dead. Does not mutate the board. **Unit tests** (>= 3): returns a pair that actually forms a word (verify via TrySwap succeeds or via finder), returns null on a crafted dead board, deterministic order on a board with multiple options. All existing tests stay green.
2. **Swap-target affordance**: while a tile is selected (and input is not locked), softly outline the 4 orthogonal neighbor cells (a subtle border on the backdrop cells from Step 10 or a translucent overlay per cell) so the player sees where a swap can go. Clear on deselect/move/lock.
3. **Hint**: `Game` menu item **Hint (`H`)** + reuse the same `OnKeyDown` pattern; on invoke: if `FindAnyValidSwap()` returns a pair, flash those two tile views (e.g. three 200 ms golden pulses — reuse/extend the Glow effect from Step 11); if null, show the existing no-moves hint prominently (brief red flash of the status text). Hint never changes score or board and is ignored while input is locked (or queued-safe: simply ignored).
4. **Move counter**: status-bar "Moves: N" counting **successful** player swaps (increments on `MoveFinished` with `Success == true` originating from a swap — shuffle/restart reset it; shuffle auto-clears do not count). Reset on restart/settings-apply.
5. Footer hint text gains "H — Hint".

## Constraints

- Core change is limited to the new engine method + tests; no changes to existing Core behavior.
- Affordance/hint visuals must not interfere with hit-testing (`CellFromPoint`) or the animation player.

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → all green (93 existing + ≥ 3 new).
- Headless harness (temporary, outside repo): FindAnyValidSwap pair verified against a real engine; selecting a tile shows exactly ≤ 4 affordance overlays which disappear on deselect; Hint on a live board pulses exactly the two returned tiles and leaves the board untouched (content-equal before/after); Moves counter increments only on successful swaps across a scripted sequence (success, fail, shuffle).
- Manual (human, later): affordance visibility, hint pulse rhythm.

Commit: `step 12: hints & selection affordance`
