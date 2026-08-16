# Step 06 — WPF UI Shell (static board, no animations)

**Depends on:** Steps 01–05. **Goal:** playable game without animation polish — board rendering, click-to-swap input, toolbar buttons, score display.

## Tasks

1. **`ConfigStore`** (app side): loads `gameconfig.default.json` (copy to output dir; `<CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>` for `data/*` too), user config at `%AppData%/Tiara/config.json` overrides defaults.
2. **`MainWindow`**:
   - Toolbar: `Restart`, `Shuffle`, `Settings` (disabled placeholder until Step 08), score `TextBlock`, combo indicator `TextBlock`.
   - `BoardControl` host sized to board; window resizes to board size.
3. **`BoardControl`** (a `Canvas` subclass or UserControl):
   - `RenderBoard(Board)` — creates a `TileView` per tile at `(col*CellSize, row*CellSize)`; keeps `Dictionary<int, TileView>` keyed by tile id.
   - Selection model: click tile → highlight; click adjacent tile → `engine.TrySwap`; click non-adjacent → move selection; same tile → deselect. Also support drag (mouse down + move to neighbor + up) as equivalent input.
   - **No animations yet**: after `TrySwap`, process the event log instantly — for each event update `RenderBoard(finalBoard)` (full re-render is acceptable in this step).
   - Show found words in a side list (`ItemsControl`) — word text + combo wave number, from `TilesRemoved`/`WaveStarted` events.
4. **`TileView`**: `Border` + `TextBlock`, rounded corners, tile id stored in `Tag`. Selected state: distinct border/fill.
5. Input lock: while processing a move, ignore clicks (flag set/cleared around `TrySwap` — groundwork for Step 07 where processing takes time).

## Checkpoint (manual)

- `dotnet run --project src/Tiara.App` → window with 8×8 letter grid, toolbar, score 0.
- Click two adjacent tiles forming a word (find one by trial; verify tiles disappear, column collapses, top fills with new letters, score increases, word appears in list).
- Click a swap that forms no word → board snaps back, no score.
- `Restart` → new board, score 0. `Shuffle` → letters rearranged.
- No exceptions in console/debugger over ~10 moves.

Also run `dotnet test` — still green.

Commit: `step 06: ui shell`
