# TIARA — Technical Plan (Prototype)

A match-3 / word hybrid: an N×N grid of letters. Swap two adjacent (orthogonal) tiles; if the swap forms a dictionary word along a 1- or 2-segment straight path, the word's tiles are removed, remaining tiles fall, new tiles spawn from the top, and the board is re-checked (combos). If the swap forms no word, it reverts.

## Technology

- **.NET 8**, C# 12.
- **Game model**: `src/Tiara.Core` — netstandard-compatible class library, **zero UI dependencies**, fully unit-testable. Deterministic given a seed (board generation uses an injectable `Random`/IRandom).
- **UI**: `src/Tiara.App` — **WPF** desktop app (Windows, per requirement). Board rendered on a `Canvas`; animations via `DoubleAnimation` with easing functions on tile Translate/Fade transforms. MVVM-light (no heavy framework).
- **Tests**: `src/Tiara.Tests` — xUnit.

## Repo structure

```
/
├─ docs/
│  └─ TECHNICAL_PLAN.md          # this file
├─ plan/                          # implementation steps (one file per step)
│  ├─ 00-OVERVIEW.md
│  ├─ 01-... through 08-...
├─ data/
│  ├─ words-full.txt              # full English word list (lowercase, one per line, committed to repo)
│  ├─ words-10k.txt               # top ~10k words, the trie input (committed, user-editable)
│  └─ gameconfig.default.json     # default config shipped with the app
├─ src/
│  ├─ Tiara.Core/                 # game model
│  │  ├─ GameConfig.cs            # N, alphabet+weights, minWordLength, seed, animation timings (UI reads these)
│  │  ├─ ConfigStore.cs           # load/save config JSON (System.Text.Json; lives in Core — as-built, see docs/PROGRESS.md step 02)
│  │  ├─ Trie.cs                  # prefix trie
│  │  ├─ DictionaryService.cs     # loads a word file, normalizes, builds the trie
│  │  ├─ Board.cs                 # grid state, swap, revert
│  │  ├─ Tile.cs                  # id + letter (id stable across falls for animation tracking)
│  │  ├─ IRandom.cs               # injectable RNG (deterministic seeds)
│  │  ├─ BoardGenerator.cs        # weighted-letter board generation + shuffle
│  │  ├─ WordFinder.cs            # 1/2-segment path search using the trie
│  │  ├─ GameEngine.cs            # orchestrates swap → find → remove → fall → age (TileMutated) → combo loop; emits event log
│  │  └─ EngineEvents.cs          # immutable event records (SwapApplied/SwapReverted, WaveStarted, TilesRemoved/Fell/Spawned, TileMutated, MoveFinished)
│  ├─ Tiara.App/                  # WPF UI
│  │  ├─ MainWindow.xaml          # board canvas + toolbar (Restart, Shuffle, Settings)
│  │  ├─ BoardControl.cs          # renders tiles, hosts the animation player
│  │  ├─ TileView.cs              # visual tile, transform-based animation
│  │  ├─ AnimationPlayer.cs       # plays engine events sequentially as animations
│  │  ├─ SettingsWindow.xaml      # edits GameConfig (N, alphabet, min length, word-list file, timings)
│  │  ├─ GameSetup.cs             # composition helper (config → trie → engine, per-file trie cache)
│  │  └─ AppConfigLoader.cs       # default config from output dir + %AppData%/Tiara/config.json override
│  ├─ Tiara.Mobile/                # Android frontend (Step 20) — MAUI, single TFM net8.0-android, C# UI (no XAML);
│  │  │                            #   lives in its own Tiara.Mobile.sln, deliberately OUT of Tiara.sln so the main
│  │  │                            #   solution keeps building on machines without the Android toolchain
│  │  ├─ Game/                     # GamePage, BoardView, TileVisual, MobileAnimationPlayer, SettingsPage
│  │  ├─ Services/                 # first-run asset bootstrap (APK assets → app data), MobileGameSetup (GameSetup twin),
│  │  │                            #   thin config/score/ui-state stores (Tiara.App cannot be referenced: net8.0-windows)
│  │  └─ Platforms/Android/        # MainActivity / MainApplication
│  └─ Tiara.Tests/
├─ tools/
│  └─ make-wordlist.ps1           # regenerates data/words-10k.txt from the two sources
└─ Tiara.sln
```

## Core design

### Config (`GameConfig`)
```json
{
  "boardSize": 8,
  "letters": "EAUIOERTYUIOPASDFGHKLCBNM",   // weighted alphabet; full alphabet + extra vowels (Step 24 default)
  "minWordLength": 5,
  "wordListPath": "data/words-game.txt",
  "seed": null,                      // null = random each run
  "spawnAttempts": 60,               // shuffle retries to get a solvable-ish board
  "allowCombos": true,               // Step 23: false = strictly single-wave moves
  "allowBentPaths": true,            // Step 23: false = straight lines only
  "allowDiagonals": true,            // Step 24: false = horizontal/vertical lines only
  "animationMs": { "swap": 180, "remove": 220, "fall": 260, "spawn": 200 }
}
```
All parameters configurable; Settings window edits and persists this file.

### Board & moves
- `Tile` has a stable `Id` and a `Letter`. The board is `Tile?[N,N]` (null = empty during cascade).
- **Swap**: only orthogonally adjacent, both non-null.
- **Validation**: after a swap, run `WordFinder` restricted to paths that pass through **at least one of the two swapped cells** (a new word cannot exist elsewhere — nothing else changed). This is the key optimization vs. a general word-finder.
- **Revert**: if no word ≥ `minWordLength` is found, the engine emits `SwapReverted` and restores the previous board state (swap back; no undo machinery needed beyond that).
- If multiple words overlap, all found words' tiles are removed in the same wave (a tile can belong to only one removal set — union).

### Word search (1- and 2-segment lines)
8 directions (orthogonal + diagonal). A candidate path starts at a cell and extends in one direction (segment 1), optionally turns **once** (±45° or ±90° relative bend, i.e., any other direction) and extends (segment 2). All cells contiguous; length ≥ minWordLength.

Algorithm (prefix-pruned DFS):
```
For each anchor cell a in {swapped1, swapped2}:
  For each of 8 directions d1:
    DFS extend from a along d1, walking the trie:
      - current node must be a valid prefix, else prune this direction
      - if node is terminal and length >= min and path contains anchor → record word
      - optionally bend once to direction d2 (d2 != d1 and d2 != -d1), continue DFS
```
Trie pruning means dead-end prefixes cut entire branches; cost is tiny for N=8, 10k words. The trie also stores `IsWord` and word string at terminal nodes.

Path shape is **toggleable** (Step 23): `allowBentPaths: false` (checkbox in Settings, default true) prunes the bend branch entirely — only the 8 straight directions count. **Diagonals are toggleable too** (Step 24): `allowDiagonals: false` (checkbox in Settings, default true) restricts every step — straight or bent — to the orthogonal directions, so words run horizontally/vertically only; it combines freely with the bend toggle (an L-shape of horizontal+vertical segments survives with diagonals off). Both flags thread through every engine finder call site (the TrySwap cascade, Shuffle's auto-clear, `HasAnyValidSwap`, `WouldCreateWord`, `FindAnyValidSwap`), so hints and dead-board detection always agree with the scoring rules.

### Gravity & spawn
- After removal: for each column, tiles fall to fill gaps (stable `Tile.Id`s preserved so UI animates the same visual tile to its new position).
- New tiles spawn at the top of each column (above-board positions reported so UI can animate them falling in).

### Combo loop
```
ApplySwap → FindWords(changedCells)
  if none → RevertSwap (emit SwapReverted) → done
  else → remove, fall, spawn → age (mutate one over-frequent letter; mutated cell joins anchors)
       → FindWords(all cells that moved, spawned or mutated)
       → repeat (combo counter++) until no words or combo cap reached → done
```
The loop is **capped** (Step 17): at most `maxComboWaves` combo waves (waves beyond the first) play per move — total waves ≤ `1 + maxComboWaves` (default 10, editable in Settings, [1..1000]). A pathological board (e.g. a one-letter alphabet with short dictionary words) that would cascade forever simply stops there; the final board is whatever the last completed wave produced and the event log still ends with `MoveFinished`. `ComboDepth` reported to the UI is therefore ≤ `maxComboWaves` (the combo indicator tops out at ×(maxComboWaves + 1)).

Combos are also **toggleable** (Step 23): `allowCombos: false` (checkbox in Settings, default true) makes every move strictly single-wave. Only the swap-anchored wave-0 search resolves the move — remove → fall → spawn, and the wave-0 aging mutation still applies (one per resolving wave, so ≤ 1 per move) — then the cascade ends without re-anchoring: no `WaveStarted(1+)`, `ComboDepth` always 0, `maxComboWaves` simply inert. Words left lying on the board after the wave (pre-existing, or accidentally formed by the falls/spawns) stay **dormant** — no background full-board scan ever sweeps them; a dormant word clears only when a future move's swap-anchored search happens to find a word through one of its cells. `Shuffle()` honors the same rule: its auto-clear runs the first wave only, so a shuffled board may legitimately keep dormant words (combo on would have cleared them).
The engine is **stateless per move**: it takes a board, returns an `EngineResult` containing the ordered event list + final board. The UI plays events sequentially as animations; the model does not wait for animations.

### Letter mutation (board aging, Step 18)
After **every** wave's spawn (initial or combo), the board ages: the engine counts letter occurrences; only letters occurring **more than twice** are candidates. One candidate letter is picked at random, then one tile carrying it; that tile keeps its id and cell but takes a **different** random letter drawn from `Config.Letters` (redraw while equal — a single-letter alphabet offers no different letter, so no mutation happens then; the move never fails because of aging). The engine emits `TileMutated(TileId, OldLetter, NewLetter, Pos)` right after `TilesSpawned`, and the mutated cell joins the next wave's anchors — an aging board can assemble words nothing else could, feeding the (still capped) cascade. All mutation draws come from the engine's `IRandom`, so a seeded game ages deterministically; the UI plays the event as a letter flourish plus a soft flash on the same tile visual.

### Dictionary
- `words-game.txt` (Step 19, shipped default): the game-grade list the trie is built from — ~31k popular English words in frequency order. Pipeline (`tools/make-wordlist.ps1`): OpenSubtitles frequency top-50k (hermitdave/FrequencyWords en_50k) ∩ lowercase hunspell entries (LibreOffice en_US.dic with the .aff affix rules expanded, so inflections like "tools" count). hunspell stores proper nouns capitalized, so keeping only lowercase stems structurally drops geographical/personal names (ohio, texas, london, paris, john, mary are all out) while keeping common nouns (tiara is in); the only hand-tuned exception is the stem "john" (a lowercase common-noun homonym). Proper names excluded structurally, not blacklisted.
- `words-10k.txt`: the legacy Step 04 default — top ~10k by frequency ∩ dwyl `words-full.txt`; still committed and selectable in Settings. Configs pinned to exactly the old default path are migrated to `words-game.txt` at load time (`AppConfigLoader` treats the legacy string as "not customized").
- `words-full.txt`: full standard English list (source: SCOWL/english-words or google-10000-english; committed to repo; includes proper names).
- `tools/make-wordlist.ps1` regenerates either list (`-List game|10k`) byte-identically from its sources, downloading them only when missing.

### UI
- `Canvas` with one `TileView` (Border + TextBlock) per tile, positioned via `Canvas.Left/Top` bound to tile Id.
- Input: click tile A then adjacent tile B (or drag) → send to engine → play events:
  1. swap animation (two tiles slide, eased),
  2. per event wave: fade-out/scale-out removed tiles, fall animation for moved tiles, drop-in for spawned,
  3. revert animation if `SwapReverted`.
- Toolbar: **Restart**, **Shuffle** (regenerate board without restarting app), **Settings** (opens `SettingsWindow`, applies config live).
- Score display: words found + combo count (simple counters).

## Risks / notes
- Board generation guarantee: with min length 5 and 10k words, random boards may have zero valid swaps. `spawnAttempts` regenerates until at least one valid swap exists (checked via brute-force over all adjacent swaps with the finder — cheap at N=8: 112 swaps × finder).
- WPF chosen for "simple Windows UI"; all model logic is UI-free so a future Avalonia/WinUI swap is trivial.
