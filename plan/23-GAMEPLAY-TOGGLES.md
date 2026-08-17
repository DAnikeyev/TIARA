# Step 23 — Gameplay Toggles: Combos On/Off and Bent-Paths On/Off (settings checkmarks)

**Depends on:** Step 20. **Executed before steps 21–22** (user request: pause 21+).

**Goal:** two boolean settings, editable as checkmarks in Settings on BOTH platforms:
1. **Combos (cascade chains)** — off = strictly single-wave moves.
2. **Path shape** — bent 1–2-segment lines vs straight lines only.

## Combo semantics (user-specified — implement exactly)

`AllowCombos = true` (default; JSON `allowCombos`).

When **false**:
- A swap resolves **only wave 0**: the existing anchor-restricted search through the two
  swapped cells (`FindWords(board, {a,b})`). Remove → gravity → spawn → mutation → done.
  **Never re-scan after falls/spawns** — no `WaveStarted(1+)`, `ComboDepth` always 0.
- Words that end up lying on the board after the wave (pre-existing, or accidentally
  formed by falls/spawns) **stay dormant** — they are never swept by any background
  full-board scan. A dormant word clears ONLY when a future move's swap-anchored search
  happens to find a word through one of its cells.
- `Shuffle()` honors the same rule: its auto-clear runs **the first wave only** — the
  shuffled board may legitimately retain dormant words (combo on would have cleared them).
- Mutation still applies to wave 0 (one per resolving wave, so ≤ 1 per move).
- `MaxComboWaves` is simply inert while combos are off.

When **true**: behavior identical to today (cap still applies).

## Path-shape semantics

`AllowBentPaths = true` (default; JSON `allowBentPaths`).

When **false**: `WordFinder` considers **straight 8-direction lines only** — the one-bend
branch is never taken. When **true**: current behavior (straight + one-bend paths).
The flag threads through every finder call site: `TrySwap` cascade, `Shuffle`,
`HasAnyValidSwap`, `WouldCreateWord`, `FindAnyValidSwap` (so hints/dead-board detection
agree with the scoring rules).

## Tasks

1. `GameConfig`: both bools (get/init, defaults true), `data/gameconfig.default.json` fields, no validation needed (booleans). Missing members default via ConfigStore.
2. `GameEngine`: honor `AllowCombos` in `RunCascade` (single-wave semantics above, incl. shuffle); pass `Config.AllowBentPaths` to every `Finder.FindWords` call.
3. `WordFinder`: `FindWords(Board, anchors, minLength, bool allowBentPaths = true)` (or overload) — straight-only mode prunes the bend branch entirely.
4. Settings UI: **checkboxes** in the WPF `SettingsWindow` ("Allow combos (cascade chains)", "Allow bent (L-shaped) word paths") and the MAUI `SettingsPage`; both round-trip through config persistence; apply = fresh round (existing behavior).
5. HowToPlay (WPF + MAUI): brief note that both rules are toggleable in Settings.
6. `docs/TECHNICAL_PLAN.md`: combo-loop + word-search sections note the toggles (same commit, per convention).

## Tests (>= 6 new; all 110 existing stay green with defaults)

- Combos off, crafted board where wave-0 removal + fall would form a second word: exactly one `WaveStarted`, no second removal, the dormant word REMAINS on the final board.
- Dormant word clears later: follow-up swap whose anchor search passes through the dormant word removes it (proves no background sweep but anchored pickup works).
- Combos off + shuffle: ≤ 1 wave in the shuffle log; dormant words may remain (assert board can contain a valid word afterwards, or at least no second wave).
- Combos on: unchanged (existing combo tests already cover; one explicit default-true assertion).
- Bent off: board with a valid one-bend word (and no valid straight word through the anchors) → no words found; same board with bent on → found.
- Bent off + straight word → still found; `FindAnyValidSwap` respects the flag (returns the straight swap only, or null where only bent swaps exist).

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → all green.
- Mobile still builds: `cd src/Tiara.Mobile && dotnet build -c Release` (JDK 11 env per README) → APK produced.
- Headless harness (temporary, outside repo, deleted; %AppData% moved aside/restored): both checkboxes appear and persist; toggling combos off and playing a would-be-combo move yields a single wave; toggling bent off makes an L-shaped word unplayable.
- Manual (human, later): flip both checkboxes, play.

Commit: `step 23: gameplay toggles (combos, bent paths)`
