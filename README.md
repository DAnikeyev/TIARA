# TIARA
Three-In-A-Row-Alphabetic Game

Word-match-3 prototype (C# / .NET 8 / WPF). See `docs/TECHNICAL_PLAN.md` for the architecture and `plan/` for the step-by-step implementation plan.

## The game

TIARA is a match-3 / word hybrid played on an N×N grid of letter tiles. You swap two orthogonally adjacent tiles; if the swap makes a dictionary word along a straight or one-bend path (5+ letters by default), the word's tiles are removed, the remaining tiles fall down, new letters drop in from the top, and the board is re-checked — cascading words score combos. If a swap forms no word, it simply reverts. Everything (board size, alphabet, word length, timings) is configurable.

## Build & run

Requires the .NET 8 SDK (Windows for the WPF app).

```
dotnet build Tiara.sln              # build everything
dotnet run --project src/Tiara.App  # launch the game
dotnet test                         # run unit tests (Tiara.Tests, xUnit)
```

The game model lives in `src/Tiara.Core` (UI-free, fully unit-testable), the WPF UI in `src/Tiara.App`, and the tests in `src/Tiara.Tests`.

> **This is the `word-trail` branch** — a different game on purpose: there is no
> swapping. Press and **drag through neighbouring tiles (diagonals included) to trace
> a word**, release to submit; valid trails clear, tiles fall, new ones drop in. The
> bend rule (one bend vs unlimited) and diagonal steps are set in Settings, the hint
> flashes a solved word, and invalid trails flash red and cost nothing.
>
> The same game runs on **Android** (`src/Tiara.Mobile`, .NET MAUI — see
> [Play on Android](#play-on-android)); the two installs are fully independent.
>
> **Smart drop (Step 26):** the falling letters are planned, not just rolled — a
> luck-biased planner refills the board towards many long, findable, winding words
> (6+ letters routinely, even on 4×4). The **Luck slider** in the main window blends
> live between honest random (0) and maximal bias (1); the **Bottom-row boost**
> toggle switches the once-per-move mutation to a smart reroll that builds words.
> Rare letters (Q/J/Z/X) are ~0.2 % of draws, and the dictionary carries 72k common
> words. How it works, with research and benchmarks: `docs/SMART-DROP.md`.

## Build a Windows release

A self-contained single-file build (runs on any 64-bit Windows, no .NET install needed):

```
dotnet publish src/Tiara.App -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -o release/Tiara-win-x64
```

Output: `release/Tiara-win-x64/` — the exe plus the `data/` folder (dictionaries + default
config) and `nlog.config`; ship the whole folder (or zip it) together. The `release/`
directory is git-ignored. Framework-dependent variant: drop `--self-contained` and the
single-file properties for a tiny build that requires the .NET 8 runtime.

## Troubleshooting & logs

Every crash and handled error is written to a rolling log file (NLog):

```
%AppData%\Tiara\logs\tiara.log
```

The fastest way there: press `Win+R`, paste `%AppData%\Tiara\logs` and hit Enter. The log rolls over daily — older days become `tiara.2026-08-17.log` files next to it and the newest 14 days are kept.

By default the file records `Info` and above: startup details (app version, .NET runtime, config file and dictionary in use, seed), configuration errors, unexpected exceptions, and the final score when the window closes. For a bug report you usually want debug detail too (round restarts, dead-board hints). Set the environment variable `TIARA_LOG_LEVEL` to `Debug` (or `Trace`) **before** starting the game, e.g. in PowerShell:

```powershell
$env:TIARA_LOG_LEVEL = 'Debug'
dotnet run --project src/Tiara.App
```

then reproduce the problem and close the game. (A permanent change can be made by editing the `tiaraLogLevel` variable in `nlog.config`, next to the executable.)

When reporting a problem, please attach:

- the log file `%AppData%\Tiara\logs\tiara.log` (plus that day's archived file if it rolled over),
- your settings file `%AppData%\Tiara\config.json`, if you have one,
- the exact steps to reproduce the issue.

**Corrupt settings self-heal.** If `%AppData%\Tiara\config.json` is unreadable (corrupt
JSON, truncated by a crash, zero-filled), the game does not fail to start — it keeps the
broken copy as `config.json.broken` (for inspection), logs a warning, and continues with
the shipped defaults. Your next Settings save writes a fresh `config.json`.

## Play on Android

`src/Tiara.Mobile` is a .NET MAUI app (single TFM `net8.0-android`, C# UI, no XAML)
that plays the same word-trail game — it references **Tiara.Core unchanged** and
re-implements the few app-side pieces that live in the WPF project. The word lists and
default config ship inside the APK; the phone and the PC are completely independent
installs (separate best scores, separate settings).

The project deliberately lives in its own `Tiara.Mobile.sln` and is **not** part of
`Tiara.sln`, so the main solution keeps building on machines without any Android
toolchain.

```
cd src\Tiara.Mobile
dotnet build -c Release        # universal APK (~55 MB, debug-signed, offline)
dotnet build -c Release -p:Abi=arm64   # or the half-size arm64 phone APK (~22 MB)
```

Prerequisites (the .NET 8 SDK band, the maui-android workload, JDK 11+, an Android
SDK), phone installation via adb or plain APK copy, release/signing recipes and an
install checklist: **[docs/ANDROID.md](docs/ANDROID.md)**.

## Documentation

Everything beyond this README lives in [`docs/`](docs/README.md) — the architecture
(`TECHNICAL_PLAN.md`), the smart-drop design with benchmarks (`SMART-DROP.md`), the
Android guide (`ANDROID.md`), how to maintain both views over one engine
(`MAINTAINING-VIEWS.md`) and the step-by-step progress log (`PROGRESS.md`).
Agent-facing working rules (including how documentation must be maintained): the
repo root [`AGENTS.md`](AGENTS.md).

## Manual checklist (PC)

- [ ] Launch: the board appears after the dictionary loads; the title bar shows the
      word count (~72k with the default list).
- [ ] Drag through neighbouring tiles: the trail highlights gold; release on a real
      word: removal flash + falling tiles + new letters; a nonsense trail flashes red
      and costs nothing.
- [ ] Drag while a move animates (or click): the animation fast-forwards to its end.
- [ ] Score counts up after a word; the words of the round and the longest one are
      listed next to the board.
- [ ] Drag the LUCK slider mid-game: higher luck visibly refills with more long,
      findable words; the Bottom-row boost toggle changes whether a tile re-letters
      after each word.
- [ ] Shuffle: letters re-deal in place. Hint: a solved word's tiles pulse; on a dead
      board the "No words left" line turns red.
- [ ] Settings: change board size, bends or word list → Apply → a fresh round starts
      under the new settings; relaunch — the settings (and best score) survived.
- [ ] Beat your best score: the "NEW BEST!" banner appears and Best updates.

## Manual checklist (Android)

Same trail checklist as the PC, plus: the luck slider and boost toggle respond on
touch, the board scales to the screen width, and killing/relaunching the app restores
the round summary. First launch unpacks the bundled dictionaries once (the composing
overlay covers it).
