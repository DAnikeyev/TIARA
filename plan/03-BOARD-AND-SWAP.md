# Step 03 — Board, Tiles, Swap/Revert, Seeded Generation

**Depends on:** Step 02. **Goal:** the pure board model — grid, tiles with stable ids, adjacency swaps, revert, and deterministic board generation.

## Tasks

1. **`Tile`**: `public sealed record Tile(int Id, char Letter);` — immutable; identity by `Id` (letter can change only by replacing the record; falls never replace tiles).
2. **`Board`** (`src/Tiara.Core/Board.cs`):
   - `Board(int size)`; `Tile? this[int row, int col]`; `IEnumerable<(int Row, int Col, Tile Tile)> Cells`.
   - `bool CanSwap((int r,int c) a, (int r,int c) b)` — both in bounds, both non-null, Manhattan distance == 1.
   - `void Swap(a, b)` and `Swap(a, b)` again reverts (swap is its own inverse — implement `RevertSwap` as plain `Swap`).
   - `Board Clone()` — deep copy (new `Tile` records are immutable, only array copy).
   - `bool Equals` / `GetHashCode` or an `EqualsContent(Board)` for tests.
3. **`BoardGenerator`**:
   - `Generate(GameConfig cfg, IRandom rng)` — fills the board sampling letters from the weighted `Letters` string; tile ids assigned 0..N²-1; next-id counter kept on the board (`int NextTileId`).
   - `IRandom` abstraction (wrap `Random`) so tests and the seed in `GameConfig.Seed` give deterministic boards.
   - `Shuffle` mode: reassign existing letters randomly (keeps multiset) — used by the UI Shuffle button.
4. **Tests**:
   - CanSwap: rejects out-of-bounds, diagonal, distance-2, null cells; accepts orthogonal neighbors.
   - Swap twice → content-equal to original board.
   - Generate with fixed seed → identical board twice; different seeds → different (almost surely).
   - All letters in generated board belong to `cfg.Letters` alphabet.
   - Weighted sampling sanity: with `Letters="AAB"`, a large generated board contains both A and B.

## Checkpoint

```
dotnet test   # → all tests pass, >= 8 new tests
```

Commit: `step 03: board, swap, generation`
