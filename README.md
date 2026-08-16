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
