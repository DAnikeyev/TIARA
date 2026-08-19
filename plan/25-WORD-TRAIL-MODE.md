# Step 25 — Word-Trail Mode (branch `word-trail`)

**Branch:** `word-trail` (main stays the swap game). **Depends on:** steps 01–24.
**Goal:** a different rules/interaction set on its own branch: no swapping — the player
**drags (mouse or touch) through adjacent tiles (diagonals included) to trace a word**;
valid words clear, tiles fall, new ones drop in.

## Rules of the mode

- Input: press on a tile, drag through 8-adjacent tiles to build a trail, release to
  submit. Moving back onto the previous tile backtracks. Works for mouse and touch.
- A trail is valid when: cells distinct, every step 8-adjacent, length ≥ min, letters
  spell a dictionary word, and the number of direction changes (bends) is within the
  configured limit — `maxBends: 1` (classic L) or `null` (unlimited, the mode default).
- Valid → tiles clear (reuse TilesRemoved/TilesFell/TilesSpawned + one aging TileMutated),
  score += word length, NO cascades (words never auto-clear; dormant words are the game).
  Invalid → `WordRejected` event, board unchanged.
- Hint: full-board solver (Boggle-style DFS, trie-pruned, bend-limited) returns a word
  path to flash. Board generation retries until a word exists.
- **The mobile app is deleted on this branch** (WPF only).
- Settings remade: bends selector (One / Unlimited) replaces the bent-paths checkbox;
  diagonals toggle still governs whether diagonal steps are allowed; combo controls are
  gone (no cascades in this mode).

## Tasks

1. Branch hygiene: `git rm -r src/Tiara.Mobile`; README/TECHNICAL_PLAN adjusted for the
   branch; commit `trail 01: remove mobile app (branch scope)`.
2. Core: `GameConfig.MaxBends` (int?, 1 vs null); `WordTrailEngine` (TryWord/events,
   FindAnyWord/HasAnyWord solver, generation retry, Shuffle re-deal, Restart); additive
   events `WordApplied`, `WordRejected`; GameEngine untouched (all 139 tests stay green).
3. Core tests (≥ 10): validation rules, bend limits 1/null, diagonal adjacency on/off,
   clear/fall/spawn/mutation event shape, score, rejection, solver finds/bend-limits/
   dead-board, determinism.
4. WPF: session abstraction (swap vs trail) behind MainWindow; BoardControl trail input
   (mouse + touch, backtrack, trail highlight); AnimationPlayer plays WordApplied/
   Rejected; Hint flashes solver path; Settings bends selector; HowToPlay rewritten.
5. Verify: build + all tests; temp headless harness (trail input → engine events →
   playback); launch smoke; README branch section; PROGRESS entry; push branch.

Commits: `trail 01…04` prefix on this branch.
