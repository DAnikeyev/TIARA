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
