# Step 11 — Word Feedback: Removal Glow, Word & Score Popups, Combo Banner

**Depends on:** Step 10. **Goal:** make matches *readable* — the player should see which tiles cleared, what word formed, and what it scored, in the game surface itself (not only the side list).

## Tasks

1. **Removal glow**: in `AnimationPlayer.PlayRemoval`, before the fade-out, flash the removed tiles with an amber glow (border/fill swap or an overlay) for ~140 ms (skippable like every other effect). Implement as a new awaitable `TileView.Glow(int durationMs)` following the existing pending-animation pattern.
2. **Word + score popups**: for each distinct word of a wave, spawn a floating label over the board — text `LASER +10` (word uppercase, points = length × (wave+1) since the engine scores Σ len × (1+wave)) — centered on the word's removed tiles' centroid, animating upward ~40 px while fading out over ~700 ms, then removing itself from the canvas. Implement a small `PopupLabel` element (TextBlock in a Border) managed by `BoardControl` (create/remove API, tracked so `RenderBoard` clears them). Fire-and-forget is fine, but they must: never block input, never survive into the next move (finish or be cleared when playback ends/cancels), and fast-forward cleanly (skip → remove immediately).
3. **Combo banner**: on wave ≥ 1 (`WaveChanged`), flash a larger centered "COMBO ×N" label over the board (~500 ms fade) using the same `PopupLabel` machinery.
4. **Score count-up**: `MainWindow.UpdateStatusBar` animates the score text from the previous value to the new one over ~400 ms (simple integer interpolation with an async loop on the UI thread; cancellable when a newer update arrives). Keep the final value authoritative on `MoveFinished`.
5. Wire the skip path: `RequestSkip`/`Cancel` must leave zero popup elements on the canvas.

## Constraints

- Prefer zero Tiara.Core changes. The per-wave points can be derived in the UI: `TilesRemoved` tiles carry `Word`; points per word = `Word.Length × (wave+1)`. (If — and only if — a Core addition makes this dramatically cleaner, e.g. exposing the found-word list per wave, it must be additive, keep all existing tests green, add new tests, and be called out in the report.)
- No timers/`DispatcherTimer` — the existing async/await + animation-task style only.

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → 93/93 (or more with added Core tests — all green).
- Headless harness (temporary, outside repo): play real successful moves (incl. a multi-wave combo) with 1 ms timings and with normal timings; assert — popups appear during playback and the canvas ends with **zero** popup elements; skip-click mid-popup leaves none; score count-up settles at the engine score; a failed swap produces no popups.
- Manual (human, later): glow readability, popup motion, combo banner, count-up feel.

Commit: `step 11: word feedback & popups`
