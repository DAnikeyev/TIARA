# TIARA documentation

This folder holds everything beyond the code: the architecture, the per-step
implementation plans, the algorithm deep-dives and the platform guides. Start with
the file that matches the question:

## I want to…

| Question | Read |
|---|---|
| Understand the game and run it | [`../README.md`](../README.md) (repo root) |
| Understand the architecture / where things live | [`TECHNICAL_PLAN.md`](TECHNICAL_PLAN.md) |
| Build, install or release the **Android** app | [`ANDROID.md`](ANDROID.md) |
| Change engine code safely with **two views** in the repo | [`MAINTAINING-VIEWS.md`](MAINTAINING-VIEWS.md) |
| Understand the **smart drop** (luck, letter bag, reroll) | [`SMART-DROP.md`](SMART-DROP.md) |
| See design research / gameplay suggestions | [`GAME_DESIGN_SUGGESTIONS.md`](GAME_DESIGN_SUGGESTIONS.md) |
| See what was done, step by step, and how it was verified | [`PROGRESS.md`](PROGRESS.md) + [`../plan/`](../plan/) |

## File map

| File | What it is | Update it when… |
|---|---|---|
| `README.md` (this file) | The documentation index | A new doc is added, renamed, or a question above changes its answer |
| `TECHNICAL_PLAN.md` | The architecture: projects, layers, the event-log contract, conventions | The architecture moves (new project, new layer, a contract change) |
| `SMART-DROP.md` | Smart drop design + algorithm + research + measured benchmarks | Smart-drop behavior, budgets, scoring or the letter bag change |
| `ANDROID.md` | Building, running, signing and releasing the Android app; its toolchain | Build steps, prerequisites, signing or release process change |
| `MAINTAINING-VIEWS.md` | How the WPF and Android views stay in sync around one engine | A new event/config field/platform capability is introduced |
| `GAME_DESIGN_SUGGESTIONS.md` | Research notes and improvement ideas (list-only) | A suggestion is implemented or a new one is researched |
| `PROGRESS.md` | The step-by-step orchestration log (one row + one entry per step) | Every landed step — no exceptions |

## The `plan/` folder (repo root, not in `docs/`)

One numbered file per implementation step (`NN-TOPIC.md`) — the brief each step was
built from. They are historical by design: they describe what was planned *at the
time*, and `docs/PROGRESS.md` records what actually happened. Do not retrofit plan
files to match later changes; write a new step file instead and note the deltas in
its PROGRESS entry.

## Documentation rules (for humans and agents)

1. **Index first.** A doc that is not in the table above effectively does not exist.
   Adding a doc = adding its row here.
2. **One home per fact.** Numbers (benchmarks, dictionary size, defaults) live in
   exactly one doc; other docs link to it. Copy-pasted numbers rot.
3. **PROGRESS.md is append-only.** Every landed step gets its row and its entry in
   the same change as the code it describes.
4. **Guides describe the present, plans describe the past.** Correct the guides
   (`ANDROID.md`, `MAINTAINING-VIEWS.md`, `SMART-DROP.md`) in place when reality
   changes; leave `plan/NN-*.md` untouched.
5. **AGENTS.md (repo root) governs agent work** — including how agents maintain these
   docs. If the two ever disagree, AGENTS.md wins and the docs get fixed.
