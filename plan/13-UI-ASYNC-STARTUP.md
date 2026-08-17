# Step 13 — Async Startup & Responsive Compose

**Depends on:** Step 12. **Goal:** the UI thread never blocks on dictionary loading or engine composition — most visible with `data/words-full.txt` (370k words), where the current synchronous `GameSetup.Compose` in `App.OnStartup` and in settings-apply freezes (or delays) the window.

## Tasks

1. **Startup**: `App.OnStartup` shows a minimal loading window immediately ("TIARA — loading dictionary…"), runs `GameSetup.Compose` on a background thread (`Task.Run` — the trie/engine are pure BCL, no UI affinity), then marshals back (dispatcher await) to construct and show `MainWindow`, closing the loader. Failures keep the current MessageBox + shutdown behavior (shown after/at the loader).
2. **Settings apply**: `MainWindow.OnSettingsClick` — after the dialog returns OK, compose **asynchronously** (background thread) while the UI stays responsive: disable the game surface + Settings (input lock style), show a wait cursor and/or small "composing…" status text, then apply on the UI thread. Errors → the existing `ShowGameError`; the running game must survive. No double-apply (guard against re-entry while composing).
3. **Seeded restart recompose** (`RestartRound` for pinned seeds) goes through the same async path.
4. Guard rails: `GameSetup`'s per-file dictionary cache stays (so most applies are instant); the loading window must not flash for cached compositions — only show it when the work is expected to be slow (e.g. show after a 100 ms delay, hide immediately when done) or keep it unconditional-but-instant; pick one, document it.
5. No `ConfigureAwait(false)` in UI code paths; all UI touches after `await` on the UI thread; exceptions from the background compose must not be observed-twice or swallowed.

## Constraints

- Tiara.Core unchanged (it is already thread-safe for this use: composition happens before any UI owns the engine; the engine itself is used single-threaded afterwards).
- Keep `dotnet test` green (no test changes expected).

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → all green.
- Headless harness (temporary, outside repo, Dispatcher STA thread): measure that composing `words-full.txt` off-thread keeps the dispatcher pumping (post N low-priority dispatcher operations during compose; assert they complete while compose is still running or at least that the UI thread was never blocked — e.g. total dispatcher stall < 50 ms across the compose); simulate settings-apply to an uncached list through the async path and assert the window's input is re-enabled and the game swapped afterwards; double-click protection verified by invoking apply twice concurrently — only one composition applied.
- Manual (human, later): cold start with words-full shows the loader briefly; settings switch feels non-blocking.

Commit: `step 13: async startup & compose`
