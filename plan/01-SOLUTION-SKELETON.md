# Step 01 — Solution Skeleton

**Goal:** a building, testable .NET 8 solution with the three projects and folder structure from `docs/TECHNICAL_PLAN.md`.

## Tasks

1. Create `Tiara.sln` at repo root with:
   - `src/Tiara.Core` — class library (`net8.0`), no dependencies.
   - `src/Tiara.App` — WPF app (`net8.0-windows`, `UseWPF=true`), project reference to `Tiara.Core`.
   - `src/Tiara.Tests` — xUnit test project referencing `Tiara.Core`.
2. Add placeholder content so nothing is empty:
   - `Tiara.Core`: `public static class VersionInfo { public const string Name = "Tiara"; }`
   - `Tiara.App`: default `MainWindow.xaml` with title "TIARA" and a text "skeleton".
   - `Tiara.Tests`: one test `Skeleton_Test()` asserting `VersionInfo.Name == "Tiara"`.
3. Create empty `data/` and `tools/` folders with a `.gitkeep` (or delay `.gitkeep` if git tracks them fine).
4. Add a root `README.md` section: one-paragraph game description + how to build/run.

## Checkpoint (verify before commit)

```
dotnet build Tiara.sln        # → Build succeeded, 0 errors
dotnet test                   # → Passed! 1 test
```
Also `dotnet run --project src/Tiara.App` opens a window titled TIARA (close it manually).

Commit: `step 01: solution skeleton`
