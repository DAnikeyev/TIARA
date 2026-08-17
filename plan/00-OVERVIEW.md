# Implementation Plan — Overview

Each step below is a separate file in `plan/`. Every step:
- is completable **independently** in a fresh chat (< 1M token context),
- depends only on **previous** steps' checkpoints,
- ends with a **verifiable checkpoint** (a command to run and expected observable result).

Read `docs/TECHNICAL_PLAN.md` first — it defines the architecture, repo layout, and algorithms every step implements.

## Steps

| # | File | Deliverable | Checkpoint |
|---|------|-------------|------------|
| 01 | `01-SOLUTION-SKELETON.md` | Solution, 3 projects, CI-runnable build | `dotnet build` succeeds; empty test passes |
| 02 | `02-DATA-AND-CONFIG.md` | `data/` word lists + `GameConfig` + loader + trie | Unit tests for config loading and trie pass |
| 03 | `03-BOARD-AND-SWAP.md` | `Board`, `Tile`, swap/revert, seeded generation | Unit tests pass incl. revert identity |
| 04 | `04-WORD-FINDER.md` | `WordFinder` (1- & 2-segment paths, trie-pruned) | Unit tests incl. pruning & anchor restriction pass |
| 05 | `05-ENGINE-CASCADE.md` | `GameEngine`: remove/fall/spawn/combo events | Unit tests incl. combo & revert scenarios pass |
| 06 | `06-UI-SHELL.md` | WPF window, board rendering, buttons, static board | App launches; board visible; Restart/Shuffle work (no animations) |
| 07 | `07-ANIMATIONS.md` | Swap, revert, remove, fall, spawn animations | Manual test script in step file passes |
| 08 | `08-SETTINGS-POLISH.md` | Settings window, config persistence, final polish | All params changeable at runtime; full checklist passes |

## Conventions for every step

- .NET 8, C# 12. Solution `Tiara.sln` at repo root.
- Projects: `src/Tiara.Core` (classlib), `src/Tiara.App` (WPF), `src/Tiara.Tests` (xUnit).
- `Tiara.Core` must never reference UI assemblies.
- Commit at the end of each step with message `step NN: <title>`.
- If a step discovers a design gap, update `docs/TECHNICAL_PLAN.md` in the same commit.

## Phase 2 — UI / menu / visual gameplay improvements (steps 09–14)

One problem per step, same rules as Phase 1 (independent steps, verifiable checkpoints,
one commit each). Steps 09–14 focus on the app, not the model: only Step 12 adds a
small Core feature (`FindAnyValidSwap`), everything else is Tiara.App.

| # | File | Deliverable | Checkpoint |
|---|------|-------------|------------|
| 09 | `09-UI-MENU-HELP.md` | Menu bar (Game/Help), How-to-Play & About, status bar | Build/tests green; headless menu-structure harness |
| 10 | `10-UI-BOARD-THEME.md` | Dark theme, board checkerboard, tile shadows/hover/pop, panel polish | Build/tests green; headless visual-state harness |
| 11 | `11-UI-WORD-FEEDBACK.md` | Removal glow, word+score popups, combo banner, score count-up | Build/tests green; popup lifecycle harness |
| 12 | `12-UI-HINTS-SELECTION.md` | FindAnyValidSwap + Hint (H), swap-target affordance, move counter | Tests green (+≥3 Core); hint/affordance harness |
| 13 | `13-UI-ASYNC-STARTUP.md` | Off-thread dictionary load & compose at startup/settings | Build/tests green; dispatcher-pump harness |
| 14 | `14-UI-SCORE-STATS.md` | Persistent high score, round stats, dead-board summary | Build/tests green; ScoreStore harness |

Because no automated eyes watch a GUI, every step compensates with a **temporary
headless harness** (built outside the repo, run, then deleted) that drives the real
controls on a Dispatcher STA thread; visual *feel* items stay on a human checklist.

## Phase 3 — stability, logging & evolving boards (steps 15–18)

Same rules: one problem per step, verifiable checkpoint, one commit each.

| # | File | Deliverable | Checkpoint |
|---|------|-------------|------------|
| 15 | `15-UI-FIXED-WINDOW-STATE.md` | Fixed window size, last-combo words list, persistent ui/settings state | Build/tests green; window-stability harness |
| 16 | `16-LOGGING-NLOG.md` | NLog crash/error logging + README troubleshooting section | Build/tests green; log-capture harness |
| 17 | `17-ENGINE-COMBO-CAP.md` | `MaxComboWaves` (default 10) infinite-loop guard | Tests green (+≥3); pathological-board test |
| 18 | `18-ENGINE-LETTER-MUTATION.md` | One tile per wave mutates (letter with >2 occurrences) | Tests green (+≥5); mutation-event harness |

Note: step 16 interprets the request's "NUNit" as **NLog** (NUnit is a test framework;
it cannot capture runtime crashes). Steps 17–18 are Core gameplay changes — engine
docs in `docs/TECHNICAL_PLAN.md` are updated in the same commits per convention.

## Phase 4 — content quality (step 19)

| # | File | Deliverable | Checkpoint |
|---|------|-------------|------------|
| 19 | `19-DICTIONARY-UPGRADE.md` | `data/words-game.txt` (30–60k popular words, no proper names) as shipped default + migration from the legacy default | Tests green; spot checks (tiara in, ohio out); byte-identical regeneration |

## Phase 5 — mobile, stability & design (steps 20–22)

| # | File | Deliverable | Checkpoint |
|---|------|-------------|------------|
| 20 | `20-MOBILE-ANDROID.md` | MAUI android app (Tiara.Core shared) + Windows build/install instructions | Signed APK builds; tests green; README section |
| 21 | `21-STABILITY-PERF.md` | Scenario matrix → zero unfixed crashes; profiled bottlenecks fixed | Tests green (regressions added); before/after numbers |
| 22 | `22-GAME-DESIGN-RESEARCH.md` | `docs/GAME_DESIGN_SUGGESTIONS.md` (list-only, measured parameters, cited sources) | File committed; no code changes |
| 23 | `23-GAMEPLAY-TOGGLES.md` | Settings checkmarks: combos on/off (single-wave semantics), bent vs straight paths | Tests green (+≥6); both platforms' Settings; mobile builds |

Execution order note: step 23 was executed BEFORE 21–22 at the user's request
("do not continue with task 21 and so on yet"); 21 (stability/perf) and 22 (design
research) remain pending. Step 21's interrupted WIP is preserved in git stash.
