# Step 05 — Game Engine: Cascades, Combos, Revert, Events

**Depends on:** Steps 02–04. **Goal:** the full move pipeline producing an ordered, animation-friendly event log.

## Tasks

1. **Events** (`src/Tiara.Core/EngineEvents.cs`), immutable records:
   - `SwapApplied(TilePos A, TilePos B)`
   - `SwapReverted(TilePos A, TilePos B)` — UI plays the reverse slide.
   - `WaveStarted(int Index)` (0 = initial, 1+ = combo waves)
   - `TilesRemoved(IReadOnlyList<RemovedTile>)` where `RemovedTile { int TileId; string Word; (int r,int c) Pos; }`
   - `TilesFell(IReadOnlyList<FallMove>)` where `FallMove { int TileId; int FromRow; int ToRow; int Col; }`
   - `TilesSpawned(IReadOnlyList<SpawnedTile>)` where `SpawnedTile { int TileId; char Letter; int Row; int Col; }` (Row = final row; UI animates from above the board)
   - `MoveFinished(MoveResult Result)` — `Result { bool Success; int WordsFormed; int ComboDepth; int Score; }`
2. **`GameEngine`** (`src/Tiara.Core/GameEngine.cs`):
   - State: `Board Board`, `GameConfig Config`, `WordFinder Finder`, `IRandom Rng`, score.
   - `IReadOnlyList<object> TrySwap((int r,int c) a, (int r,int c) b)`:
     1. Validate `CanSwap` (else throw / return empty with error event).
     2. Swap; find words anchored at a and b. If none → swap back, emit `SwapApplied` + `SwapReverted` + `MoveFinished(failed)`.
     3. Else loop: emit `WaveStarted(i)`; union all found words' tiles → `TilesRemoved`; apply gravity per column (tiles fall, empty gaps at top) → `TilesFell`; spawn new letters for gaps → `TilesSpawned`; score += Σ word lengths × (1 + comboIndex); re-find words anchored at **every cell that moved or spawned this wave**; repeat until no words. Emit `MoveFinished`.
   - Gravity: within a column, non-null tiles compact downward preserving order; nulls become top gaps filled by spawn.
   - Spawned tiles get fresh ids from `Board.NextTileId`.
   - `Restart()` — regenerate via `BoardGenerator`; `Shuffle()` — `BoardGenerator.Shuffle` then **run the cascade loop** from scratch on the shuffled board (auto-clear any accidental words, combos count into score).
   - `HasAnyValidSwap()` — brute-force over all adjacent swaps (used by generator/UI).
3. **Board generation upgrade**: in `BoardGenerator.Generate`, retry up to `cfg.SpawnAttempts` until `HasAnyValidSwap()` (needs a `WordFinder` + config); on exhaustion use the last attempt and log via an event/out-param.
4. **Tests**:
   - Invalid swap (non-adjacent) → error, board unchanged.
   - Valid word swap → events in correct order; final board has no nulls; total tiles == N².
   - Failed swap → `SwapReverted`, board content-equal to before.
   - Combo: hand-crafted board where a removal + fall forms a new word → `WaveStarted(1)` emitted, words from both waves counted. (Build with a small custom trie and controlled spawn RNG so the falling letters are deterministic.)
   - Tile ids: every removed tile id existed before; every spawned id is fresh; fell tiles keep their ids.
   - Score arithmetic for a 2-wave move.
   - Full random regression: 200 seeded random boards × 50 random swaps each — no exceptions, board invariant (N² tiles, all letters in alphabet) holds after every move.

## Checkpoint

```
dotnet test   # → all tests pass, >= 8 new engine tests incl. the 200-board regression
```

Commit: `step 05: engine cascade`
