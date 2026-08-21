# Maintaining two views over one engine

TIARA has two frontends over one shared game model:

```
                 ┌────────────────────────┐
                 │  src/Tiara.Core        │   the game: Board, Trie, WordFinder,
                 │  (net8.0, UI-free)     │   WordTrailEngine, GameEngine,
                 └───────────┬────────────┘   SmartDropPlanner, GameConfig…
              references it, │ │  references it,
        unchanged, from both │ │ unchanged, from both
        ┌────────────────────┘ └───────────────────┐
        │                                        │
┌───────▼────────────────┐            ┌───────────▼─────────────┐
│ src/Tiara.App (WPF)    │            │ src/Tiara.Mobile (MAUI) │
│ net8.0-windows         │            │ net8.0-android          │
│ MainWindow, BoardControl│           │ GamePage, BoardView     │
│ SettingsWindow, …      │            │ SettingsPage, …         │
└────────────────────────┘            └─────────────────────────┘
```

The contract between the layers is the **event log**: every move is a
`IReadOnlyList<IEngineEvent>` and every view is a player of that log. Everything the
views need to know about a move is in the events; everything the engine knows about
the view is nothing.

## The rules

1. **Tiara.Core stays UI-free.** No WPF/MAUI types, no colors, no layout, no file
   dialogs. Platform storage (where config/scores live) is re-implemented thinly per
   view (`ConfigStore` is the exception — it is pure file IO and shared).
2. **Game rules live in the engine.** Luck, mutation mode, bend rules, scoring — if a
   view computes a game decision, it is wrong.
3. **Views own presentation only.** Animation timings (read from
   `GameConfig.AnimationMs`), colors, hit-testing, platform dialogs.
4. **The mobile project is never in `Tiara.sln`** — machines without the Android
   toolchain must keep building `dotnet build Tiara.sln`. It has its own
   `Tiara.Mobile.sln`.

## Change checklists

### The engine emits a new event (or changes one)

- [ ] Update `EngineEvents.cs` (the record + its doc comment — the doc comment *is*
      the contract description for both view authors).
- [ ] Teach both animation players: `src/Tiara.App/AnimationPlayer.cs` and
      `src/Tiara.Mobile/Game/MobileAnimationPlayer.cs` (each has a `switch` over the
      event types; an unhandled event silently no-ops, which is the safe default —
      but decide it consciously).
- [ ] Add a test in `Tiara.Tests` covering the event's shape and semantics; engine
      tests are the only place event semantics are verified.
- [ ] Mention the new event in `TECHNICAL_PLAN.md`'s event list if it changes the
      contract.

### A new `GameConfig` field

- [ ] Add the property + validation to `GameConfig.cs`, default + JSON shape to
      `data/gameconfig.default.json` (they are test-locked together).
- [ ] Expose it on the engine(s) if it is live-adjustable (see `Luck` for the
      pattern: config seeds it, engine exposes a settable property).
- [ ] Add it to **both** settings surfaces: WPF `SettingsWindow.xaml(.cs)` and mobile
      `SettingsPage.cs` — build + validate + round-trip on each.
- [ ] If it changes gameplay, update the How-to-Play texts (WPF
      `HowToPlayWindow.xaml.cs` and mobile `HowToPlayPage.cs`) and the relevant doc
      (`SMART-DROP.md` for drop/mutation settings).

### An engine behavior change (scoring, cascade, trails)

- [ ] Tests first in `Tiara.Tests` (the engine suites; scripted-RNG style for
      determinism).
- [ ] The views should need **no** change — if they do, the change leaked presentation
      into the engine. Rethink.
- [ ] New step: `plan/NN-TOPIC.md` brief + `docs/PROGRESS.md` row and entry.

### A view-only change (theme, layout, gestures)

- [ ] No Core change, no plan file — a PROGRESS entry is enough for anything
      non-trivial. Keep the twin screens recognizable: the two apps are deliberately
      same-looking.

### Dictionary / data change

- [ ] Regenerate via `tools/make-wordlist.ps1` (see its header), update the count
      expectations in `DictionaryServiceTests`, and re-sync any shipped copies
      (`data/`, the APK bundles them automatically from `data/`).
- [ ] Remember the planner consumes the list order as popularity rank — frequency-
      ordered lists are a hard requirement.

## Where the twins diverge on purpose

| Piece | WPF | Android | Why |
|---|---|---|---|
| Composition | `App.xaml.cs` + `GameSetup` | `GamePage` + `MobileGameSetup` | Different storage roots, different threading |
| Persisted bests | `ScoreStore` (%AppData%) | `MobileScoreStore` (app data dir) | Core must stay UI-free; stores are thin |
| Trail aiming | `BoardControl.StepFromPoint` | `BoardView.StepFromPoint` | Same algorithm (45° sectors, 0.6-cell gate), different pointer APIs — keep the constants in sync when one is tuned |
| Input lock/skip | mouse capture | pointer gestures | Platform gesture plumbing |

When you tune a shared-feel behavior (aiming constants, pulse counts, animation
curves), change both twins in one commit and note it in PROGRESS.
