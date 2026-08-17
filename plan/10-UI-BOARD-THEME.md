# Step 10 — Board & Tile Visual Theme

**Depends on:** Step 09. **Goal:** a coherent dark visual theme and richer tile visuals — the board should look like a game, not a prototype.

## Tasks

1. **Window & panels theme**: consistent dark background for the window (`#1B1F27`-ish), dark chrome for the words panel (restyled `GroupBox` or a `Border`+header), styled `StatusBar`, footer text colors already dark-friendly. Do not touch system window chrome (title bar) beyond `Background`.
2. **Board backdrop**: `BoardControl` renders a checkerboard of cell rectangles behind the tiles (alternating two subtle shades, e.g. `#262C37`/`#2A3140`), created in `RenderBoard` **before** tile views so tiles stay on top; plus a rounded outer frame with padding (the existing host `Border` in `MainWindow.xaml` can carry the frame). Cell backgrounds must use `TileView.CellSize` math — no layout changes to tiles.
3. **Tile visuals** (in `TileView`):
   - Soft drop shadow (`DropShadowEffect`, subtle — mind perf with N=20 boards; keep blur radius small, or apply via a frozen style).
   - Hover state: mouse-over lightens the border/fill (triggers or code-behind; must not fight the selection state — hover only when not selected).
   - Selected state: keep the golden fill, add a one-shot scale "pop" (e.g. 1.0→1.08→1.0, ~150 ms) using the existing `PendingAnimation` machinery; no infinite animations that could leak clocks.
   - Vowels (A, E, I, O, U) get a warm letter color, consonants the current ink — subtle differentiation to help path reading.
   - Letter font size scales from `CellSize` (e.g. `CellSize * 0.43`) instead of the hardcoded 24.
4. **Words panel polish**: each entry shows the word and its score contribution if cheaply available (word length × (wave+1) multiplier is derivable — `WordEntry` already has wave; add "W2  LASER  +12" style text), monospaced font for the word column, wave badge colored for wave ≥ 1 (combo).
5. **Shuffle letter-swap flourish**: when `SyncTileLetters` changes a view's letter, do a quick 120 ms fade-down/fade-in of the text (not blocking — fire and forget with the pending-animation cleanup rules).

## Constraints

- No Tiara.Core changes.
- No layout math changes: `CellSize`, `PositionOf`, `SetCell` semantics stay identical (animations and hit-testing depend on them).
- All new animations must respect the existing cleanup rules (no leaked clocks/handlers; `FastForward` safe).

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → 93/93.
- Headless harness (temporary, outside repo): render a real board; assert N² tile views **plus** N² backdrop cells, backdrop cells are behind tiles (lower Z or added first), hover/selected states toggle visual properties without breaking `TileAt` hit mapping, vowel vs consonant letter colors differ, shuffle letter change completes its flourish task; no orphaned animations after `FastForward`.
- Manual (human, later): overall look, shadow/hover/selected feel, words panel.

Commit: `step 10: board & tile theme`
