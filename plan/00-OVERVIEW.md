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
