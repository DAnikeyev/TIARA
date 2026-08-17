# Step 09 — Menu Bar, Help Dialogs & Status Bar

**Depends on:** Step 08 (complete prototype). **Goal:** a proper application menu (the user asked for one), help content, and a cleaner top-level layout: menu on top, game in the middle, status bar at the bottom.

## Tasks

1. Replace the `ToolBarTray` in `MainWindow.xaml` with a WPF `Menu`:
   - **Game**: New Board (`R`, shown as gesture text), Shuffle (`S`), separator, Hint is NOT in this step (comes in Step 12 — keep the slot free), Settings…, separator, Exit.
   - **Help**: How to Play…, About….
   - Keep the existing click handlers (`OnRestartClick`, `OnShuffleClick`, `OnSettingsClick`); add `Exit` (closes the app after `Player.Cancel()`).
2. Move Score / Combo (and the words-found count) out of the toolbar into a `StatusBar` at the bottom of the window (above the existing footer hints, or merge the footer hints into the StatusBar's right side — one bar total).
3. `HowToPlayWindow` (or a reusable simple dialog): explains the rules in plain text — swap two orthogonally adjacent tiles; if a dictionary word of ≥ min length forms along a straight or one-bend path through the swapped tiles, those tiles clear; tiles fall, new ones drop in, chains (combos) score multiplied; invalid swaps revert. Mention R/S shortcuts and skip-click.
4. `About` dialog: game name, "prototype", dictionary size + path in use, .NET version — reuse the composition's `WordCount`.
5. Keyboard shortcuts must keep working (R/S via `OnKeyDown`); menu items show the gesture text (`InputGestureText`).

## Constraints

- No Tiara.Core changes.
- No visual redesign of the board itself (Step 10's job) — this step is structure/navigation only.

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → 93/93.
- Headless harness (temporary, outside the repo, deleted after): instantiate `MainWindow` with a real composition on a Dispatcher STA thread; assert the menu exists with the expected items (Game: New Board/Shuffle/Settings/Exit; Help: How to Play/About), that Exit/New Board/Shuffle command handlers are wired (invoke the ones that are safe headlessly — e.g. open and close the How-to-Play dialog programmatically), and the StatusBar shows score/combo.
- Manual (human, later): menu opens, dialogs readable, gestures shown.

Commit: `step 09: menu, help & status bar`
