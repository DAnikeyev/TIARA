# Step 15 — Fixed Window Size, Last-Combo Words List, Persistent UI State

**Depends on:** Step 14. **Goal:** the window stops growing as words accumulate (the words list keeps only the most recent combo's words in a fixed-height panel), and both game settings and window placement persist across app restarts.

## Tasks

1. **Fixed window size**: the words panel gets a fixed height tied to the board's pixel height (boardSize × `TileView.CellSize`, recalculated when the board size changes) so its `ScrollViewer` scrolls internally instead of stretching the window. With the panel height fixed, the window's `SizeToContent` layout becomes stable per board size — the window must NOT change size while words are found. Verify the height math on settings-apply (board size 6 vs 8 vs larger) and clamp the window to the primary screen's workable area if a huge board (e.g. 20×20) would overflow.
2. **Words list = last combo only**: the list clears at the start of each player move (and each shuffle) so it always shows exactly the most recent move's words/waves. The round stats row (words/moves/best combo/longest — Step 14) keeps accumulating normally; only the list itself is per-move. A tiny "Last combo" header label makes the semantics obvious.
3. **Persistent UI state**: new `UiStateStore` (app side, `src/Tiara.App/UiStateStore.cs`) persisting `%AppData%/Tiara/uistate.json` — `{ windowLeft, windowTop, windowWidth, windowHeight }` — saved on window close, restored on startup (clamped into the primary screen's bounds so a monitor change can't strand the window; corrupt/missing file → defaults, never throws). `SizeToContent` and manual bounds fight each other: on first show size to content, then record the final bounds.
4. **Settings persistence audit**: prove end-to-end that changing settings → app restart (fresh `AppConfigLoader.LoadEffective()`) yields the changed values (board size, letters, min length, timings, seed, word list). If anything fails to round-trip, fix it. The Settings dialog pre-fills from the effective config.

## Constraints

- No Tiara.Core changes.
- No gameplay changes.

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → 96/96.
- Headless harness (temporary, outside repo, deleted after; STA dispatcher + shown off-screen window + AppData backup/restore, lessons from steps 09–14): play a multi-move session incl. a long combo — window `ActualHeight`/`ActualWidth` never change after the first layout while words accumulate; the list holds only the last move's entries (verify counts after each move) while round stats keep totals; uistate round trip (move/resize → close → reopen restores bounds, clamping verified with an off-screen bogus saved position); settings round trip through `LoadEffective` after `ConfigStore.Save`.
- Manual (human, later): window doesn't jump; list scrolls; reopened window is where you left it.

Commit: `step 15: fixed window, last-combo words, persistent ui state`
