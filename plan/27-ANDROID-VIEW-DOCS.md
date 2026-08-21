# Step 27 — Android view for word-trail + documentation structure (branch `word-trail`)

**Depends on:** steps 01–26. **Goal:** bring the Android frontend back (it was removed
from this branch in trail 01) and rebuild it for the trail game and smart drop; give
the repo a structured documentation system with agent-maintenance rules; produce a
tested Android release with install instructions.

## Deliverables

1. **`src/Tiara.Mobile` restored from `main` and adapted to trail mode**:
   - `MobileGameSetup` composes a `WordTrailEngine` (smart drop included — the engine
     owns its planner, so luck/reroll work on mobile unchanged).
   - `BoardView` input re-made as drag-to-trace: board-level `PointerGestureRecognizer`,
     press starts a trail, moves extend it with the WPF twin's 45°-sector aiming
     (0.6-cell activation gate, √2−1 sector ratio, backtrack onto the previous tile),
     release submits; tiles are input-transparent; skip-tap while locked.
   - `MobileAnimationPlayer` handles `WordApplied` (word popup) and `WordRejected`
     (red rejection flash via the new `TileVisual.RejectPulse`).
   - `GamePage`: trail moves, `FindAnyWord` hint flash, `HasAnyWord` dead-board
     detection, score/words/moves/best status, per-round words list, and the
     **live smart-drop row** — LUCK slider writing `Engine.Luck` + "Boost" checkbox
     toggling `Engine.MutationMode` (smartBottomRow ↔ none), synced on every composition.
   - `SettingsPage`: trail fields (bends picker, diagonals) + luck entry + mutation
     picker; `HowToPlayPage`: the trail rules text (same as the WPF window).
2. **csproj `Abi` switch**: `-p:Abi=arm64` sets `RuntimeIdentifiers` locally (a global
   CLI `-p:RuntimeIdentifiers` flows into plain-net8.0 `Tiara.Core` and breaks it) —
   half-size phone APK.
3. **Documentation structure** (this step's second half):
   - `docs/README.md` — the index: "I want to…" table, file map, update triggers,
     documentation rules.
   - `docs/ANDROID.md` — prerequisites (this machine + fresh), build, install
     (adb/APK copy), release and signing recipes, emulator notes.
   - `docs/MAINTAINING-VIEWS.md` — the layering contract (engine = truth, views =
     event-log players), change checklists per change type, intentional twin divergence.
   - `AGENTS.md` (repo root) — agent working rules: layout, commands (incl. the
     .NET 8 SDK pin for Android), the working rules, and the doc-maintenance rules
     (index-first, one-home-per-fact, append-only PROGRESS, plan files are briefs).
   - Root `README.md` restructured as the entry point with pointers; swap-era
     checklists replaced with trail-era ones.
4. **Release**: universal (~55 MB) + arm64 (~22 MB) debug-signed APKs in
   `release/Tiara-android/` with `release/Android-INSTALL.md` (end-user copy-paste
   instructions); `release/` stays git-ignored per repo convention.

## Verification

- `dotnet build Tiara.sln` 0 warnings/errors; `dotnet test` 174/174 (Core untouched
  by the view work).
- Android: `MSBuild.dll` (SDK 8.0.314) Release builds green for both universal and
  arm64; APKs produced and packaged into `release/Tiara-android/`.
- On-device manual checklist lives in `docs/ANDROID.md` / `README.md` (press-drag
  release maps to mouse in the emulator for smoke tests).
