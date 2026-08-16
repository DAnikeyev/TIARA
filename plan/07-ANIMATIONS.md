# Step 07 — Fluent Animations

**Depends on:** Step 06. **Goal:** play the engine's event log as a smooth animation sequence; tiles become persistent visuals moved by transforms.

## Tasks

1. **Refactor `TileView` to transform-based positioning**: position = `TranslateTransform` on the tile; `Canvas.Left/Top` stay 0. Add helpers `MoveTo(row, col, durationMs, ease)` and `FadeOut/scaleOut`, `DropIn` (animate from `row - spawnHeight` to `row`).
   - Easing: `CubicEase { EasingMode = EaseOut }` for falls, `EaseInOut` for swaps.
   - `MoveTo` returns a `Task` (use `TaskCompletionSource` + `Completed`/`CurrentStateInvalidated`, or `async/await` with `Storyboard`).
2. **`AnimationPlayer`** in `BoardControl`:
   - Consumes the engine event list **sequentially**:
     - `SwapApplied` → animate both tiles sliding to swapped cells (parallel), `swap` ms.
     - `TilesRemoved` → parallel fade+shrink, `remove` ms; then remove views from dictionary/canvas.
     - `TilesFell` → parallel falls to new rows, `fall` ms (longer falls look better with the same duration + ease-out; keep simple: fixed duration).
     - `TilesSpawned` → create views above the board, parallel drop-in, `spawn` ms.
     - `WaveStarted` → update combo indicator ("Combo x2"), brief (no wait).
     - `SwapReverted` → slide both tiles back.
     - Between waves: small 60 ms gap for readability.
   - Keep input locked until `MoveFinished` played; **skip/fast-forward** button: clicking anywhere mid-animation finishes the current move instantly (set all transforms to final state, clear animation queue) — cheap to implement, big usability win.
   - Durations read from `GameConfig.AnimationMs`.
3. Board re-render must no longer run after each move — the animation player is now the source of truth for visuals; `RenderBoard` only on Restart/Shuffle/settings change.
4. Timer-free: purely Storyboard/Task based; ensure no leaks (remove Completed handlers, remove dead TileViews from the canvas).

## Checkpoint (manual test script)

Run the app and verify each item:
1. Swap forming a word: tiles visibly slide, matched tiles shrink/fade out, survivors slide down, new tiles drop from above — one continuous, smooth sequence, no teleporting.
2. Failed swap: slide out, pause a beat, slide back.
3. Combo: after a fall-created second match, combo label updates and a second remove/fall wave plays automatically.
4. Rapid clicking during an animation is ignored; skip-click finishes instantly and board is consistent with score.
5. `Restart`/`Shuffle` reset visuals cleanly (no stale tiles left on canvas).
6. Let a 10-move session run — no growing memory/CPU (visual check: task manager steady).

`dotnet test` still green (model untouched; only UI changed).

Commit: `step 07: animations`
