# Step 20 — Android Frontend (MAUI, built from Windows) + Launch Instructions

**Depends on:** Step 19. **Goal:** a real Android app sharing Tiara.Core, buildable on this
Windows machine, installable on the user's phone, with complete build/launch instructions.

## Preflight facts (verified on this machine, 2026-08-17)

- .NET SDKs 8/9/10 present (CLI default 10.0.201); **android workload 36.1.30 already installed** (via VS 17.14) — ios/maccatalyst too; MAUI templates (`dotnet new maui`) available.
- **JDK 11 present** at `C:\Program Files\Microsoft\jdk-11.0.16.101-hotspot` (set JAVA_HOME to it; if the build demands 17+, download a Microsoft OpenJDK **zip** user-scope — no admin available: NOT-ADMIN).
- Android SDK NOT at `%LOCALAPPDATA%\Android\Sdk`. Locate it (VS-bundled candidates: `C:\Program Files\Android`, `C:\Program Files (x86)\Android\android-sdk`, `C:\Android`) or auto-install user-scope via `dotnet build -t:InstallAndroidDependencies -p:AcceptAndroidSDKLicenses=true -p:AndroidSdkDirectory=<dir>`; adb comes with platform-tools.
- 369 GB free disk; network OK.

## Tasks

1. **Project** `src/Tiara.Mobile` — .NET MAUI app, **single TFM net8.0-android** (no iOS/Windows targets), reference `Tiara.Core` (must NOT reference Tiara.App — it is WPF/net8.0-windows). Keep it OUT of `Tiara.sln` (its own `Tiara.Mobile.sln` or standalone csproj) so the main solution keeps building everywhere without mobile toolchains; document that choice. Set `JAVA_HOME`/`AndroidSdkDirectory` via a `Directory.Build.props` or documented env, not machine-wide changes.
2. **Bootstrap on-device data**: MAUI app assets bundle `data/words-game.txt`, `words-10k.txt`, `words-full.txt`, `gameconfig.default.json`; on first run copy them into the app's data directory, then reuse **Tiara.Core unchanged** (`ConfigStore`, `DictionaryService`, `GameEngine`, `ScoreStore` is in Tiara.App — reimplement a thin Preferences/file-backed best-score on mobile). Config + ui state + high score persist in the app data dir. A small mobile-side composition class replaces `GameSetup` (which lives in the WPF project).
3. **Game UI** (match the WPF app's features; simple is fine):
   - Board as a grid/AbsoluteLayout of tile visuals, tap-to-select then tap-adjacent-to-swap (plus swipe as equivalent), same selection semantics; tap during animation = skip.
   - Toolbar/buttons: New Board, Shuffle, Hint (FindAnyValidSwap pulse), Settings; status: score (plain text ok), combo, moves, best, no-moves hint.
   - Event playback mirroring `AnimationPlayer` semantics: swap slide, removal fade/shrink, falls, spawn drop-ins, mutation letter change, word + score popups optional-but-nice; durations from `GameConfig.AnimationMs`.
   - Settings page: board size, min word length, letters, seed, word list (bundled choice), spawn attempts, max combo waves, timings; validated via `GameConfig.Validate()`; apply = fresh round, persisted.
   - "Last combo" words list (fixed-height, scrollable).
4. **Windows build & phone-install instructions** — README section "Play on Android from Windows": prerequisites as installed above (+ exact env vars), build command (`dotnet build src/Tiara.Mobile -c Release`), where the APK lands (`bin/Release/net8.0-android/*-signed.apk`), and two install paths: (a) USB — enable Developer options + USB debugging, `adb install -r <apk>`; (b) copy the APK to the phone and open it (allow unknown sources). State clearly: debug-signed, offline-playable, phone and PC are independent installs.
5. If MAUI/android-only turns out unbuildable after honest effort (toolchain errors), fall back to a plain `dotnet new android` app (C# UI, no MAUI) — same features. Document whichever path was taken and why.

## Constraints

- Tiara.Core: **zero changes** (it already has everything; this is a UI-only addition).
- No admin/elevated installs; user-scope only; nothing installed machine-wide without listing it in the README.
- Do not commit APKs/bin artifacts.

## Checkpoint

- `dotnet build src/Tiara.Mobile -c Release` (with the documented env) → **produces a signed APK**; report its path + size.
- `dotnet build Tiara.sln` still green; `dotnet test` → 110/110.
- README section complete and accurate (a fresh machine list vs this machine's preinstalled bits clearly separated).
- Manual (user, with phone): install APK, play a few moves — checklist in README.

Commit: `step 20: android frontend`
