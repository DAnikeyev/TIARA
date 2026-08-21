# AGENTS.md — how to work in this repo

Guidance for coding agents (and future you). Read this before making changes; it
exists so agent work lands consistent, verified and documented.

## What this repo is

TIARA is a word game: an N×N letter grid where the player **drags through
neighboring tiles to trace words** (the `word-trail` branch — `main` still carries the
older swap-based game and must not be touched from this branch). One shared engine,
two views:

| Path | What |
|---|---|
| `src/Tiara.Core` | The whole game, UI-free (net8.0): `Board`, `Trie`, `WordFinder`, `WordTrailEngine`, `GameEngine` (legacy swap mode), `SmartDropPlanner` (luck-biased letter drops), `LetterBag`, `NGramModel`, `GameConfig`/`ConfigStore` |
| `src/Tiara.App` | WPF view (net8.0-windows): `MainWindow`, `BoardControl`, `AnimationPlayer`, settings |
| `src/Tiara.Mobile` | Android view (net8.0-android, MAUI, C# UI — no XAML): `GamePage`, `BoardView`, `MobileAnimationPlayer`; own solution, **never** add it to `Tiara.sln` |
| `src/Tiara.Tests` | xUnit suite over Core (engine contracts, smart drop, determinism) |
| `tools/Tiara.Bench` | Stopwatch benchmarks (`smartdrop`, `dict`, `find`, `tryswap`, … groups) |
| `tools/make-wordlist.ps1` | Regenerates `data/words-game.txt` (frequency-ranked, no names) |
| `data/` | Word lists + `gameconfig.default.json` (test-locked to `GameConfig.Default`) |
| `docs/`, `plan/` | See "Documentation" below |
| `release/` | Built artifacts only — **git-ignored**; never commit build output |

## Commands that matter

```
dotnet build Tiara.sln            # everything except the Android app
dotnet test                       # the full suite — must be green before any commit
dotnet run -c Release --project tools/Tiara.Bench/Tiara.Bench.csproj smartdrop
                                  # perf guardrails when touching Core hot paths
```

The Android app builds only with the **.NET 8 SDK** (`src/Tiara.Mobile/global.json`
pins it — build from inside that directory, or from anywhere via):

```
dotnet exec "C:/Program Files/dotnet/sdk/8.0.314/MSBuild.dll" \
  C:/Repos/GitHub/TIARA/src/Tiara.Mobile/Tiara.Mobile.csproj \
  -restore -p:Configuration=Release          # universal APK
… -p:Abi=arm64                               # half-size phone APK
```

Full prerequisites, install paths and signing: `docs/ANDROID.md`. If you cannot build
the APK in your environment, say so — never claim an Android build you did not run.

## Working rules

1. **Engine = truth, views = players.** Game decisions (scoring, trails, luck,
   mutation) live only in `Tiara.Core`; views render event logs. Changing an engine
   behavior must not require view changes — if it does, rethink the boundary.
   Checklists for cross-layer changes: `docs/MAINTAINING-VIEWS.md`.
2. **Two views, one commit.** Anything user-facing lands on both WPF and MAUI in the
   same change (settings fields, help text, new events). Keep the twins' shared
   constants (aiming thresholds, pulse counts) in sync.
3. **Tests are the bar.** New Core behavior ships with tests; scripted-RNG tests pin
   determinism; performance-relevant changes quote before/after bench numbers.
   `dotnet test` green is the minimum before committing. Do not weaken an assertion
   to make a change pass — investigate instead.
4. **Determinism is a feature.** Everything random flows through the engine's seeded
   `IRandom`; no clocks in game logic; budgets (not timeouts) bound searches. Luck 0
   must stay bit-identical to the legacy random game.
5. **Commit message style**: `trail NN: summary` (this branch's convention) —
   imperative, one line, body explains why. Never commit build output or APKs.
6. **Never force-push, never touch `main` from this branch.**

## Documentation — how to maintain it (required reading)

The documentation system is described by `docs/README.md` (the index). The rules in
short, and what an agent must do:

- **`docs/README.md` is the index.** Adding/renaming any doc = updating its table in
  the same change. A doc not in the index does not exist.
- **One home per fact.** Numbers (benchmarks, dictionary size, defaults) live in one
  doc and are linked, never duplicated. If you change a number, find its home.
- **`docs/PROGRESS.md` is append-only and mandatory.** Every landed step — including
  agent-executed ones — gets its table row and log entry in the same commit as the
  code. Entries record what was done, how it was verified, and instructive surprises.
- **`plan/NN-TOPIC.md` files are the brief for one step**, written *before*
  implementing (they are the thinking-out-loud artifact). Number them `NN+1` after
  the current last file; keep them concise; never retrofit old plan files — write a
  new one instead.
- **Guides describe the present.** `docs/ANDROID.md`, `docs/MAINTAINING-VIEWS.md`,
  `docs/SMART-DROP.md` and the root `README.md` are corrected in place when reality
  changes (build steps, algorithms, benchmarks). A change that invalidates a guide
  and does not fix it is incomplete.
- **Root `README.md`** stays the five-minute entry point: what the game is, how to
  build/run/test, where the deeper docs live. Branch-level behavior notes belong in
  its branch section.

An agent finishing a task should be able to answer: *which docs did this change
invalidate, and did I fix them?* If the answer is "none", say why in the summary.

## Verification checklist before committing

- [ ] `dotnet test` green (full suite, not a filter)
- [ ] `dotnet build Tiara.sln` 0 warnings / 0 errors
- [ ] Android project builds if `src/Tiara.Mobile/**` or shared engine events/config
      changed (APK output exists)
- [ ] Docs updated per the rules above; PROGRESS row + entry written
- [ ] No stray scratch files, no build artifacts staged, `.gitignore` respected
