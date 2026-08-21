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
> flashes a solved word, and invalid trails flash red and cost nothing. The Android
> frontend exists only on `main` (it was removed here); everything else — settings
> persistence, high score, logs, animations — is shared behavior.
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

## Play on Android from Windows

> **Not on this branch.** The Android frontend lives on `main`; the `word-trail` branch
> removed it (`git rm -r src/Tiara.Mobile`). Check out `main` for the instructions below.

`src/Tiara.Mobile` is a .NET MAUI app (single TFM `net8.0-android`, C# UI, no XAML) that
plays the same game as the WPF app — it references **Tiara.Core unchanged** and
re-implements the few app-side pieces (composition, config/best-score/ui-state stores)
that live in the WPF project. The word lists and `gameconfig.default.json` are bundled
inside the APK and copied into the app's private data directory on first launch; config,
best score and the round summary persist there. The phone and the PC are completely
independent installs: separate best scores, separate settings.

The project deliberately lives in its own `src/Tiara.Mobile/Tiara.Mobile.sln` and is
**not** part of `Tiara.sln`, so the main solution keeps building on machines without any
Android toolchain — `dotnet build Tiara.sln` never needs a JDK, an Android SDK or MAUI.

### Prerequisites — already on this machine (as of 2026-08-17)

Nothing to install; the build just works from a plain shell:

- .NET SDK 8.0.314 (also 7/9/10 installed; `src/Tiara.Mobile/global.json` pins 8.0.3xx).
- .NET android workloads for the .NET 8 band: `android` 34.0.43 (via VS 17.14) and
  `maui-android` 8.0.3 (installed during Step 20 with `dotnet workload install maui-android`
  — user-scope, no admin).
- JDK 11 at `C:\Program Files\Microsoft\jdk-11.0.16.101-hotspot`.
- Android SDK at `C:\Program Files (x86)\Android\android-sdk` (platforms android-34/35,
  build-tools 35.0.0, platform-tools incl. adb).
- `src/Tiara.Mobile/Directory.Build.props` points the build at exactly these JDK/SDK
  locations, so no environment variables are needed. The copy of `NuGet.config` in
  `src/Tiara.Mobile` keeps machine-wide NuGet mirrors out of the restore.

### Prerequisites — fresh machine

1. .NET 8 SDK (8.0.3xx or later 8.0-feature band). **Why not the .NET 10 CLI?** .NET 10
   refuses `net8.0-android` builds — it EOL-pins the TFM to API level 21, for which no
   reference assemblies ship. `global.json` in `src/Tiara.Mobile` pins the 8.0.3xx band
   (and building it from anywhere else with a newer SDK fails immediately with a message
   pointing back to this section), so the default SDK of the machine does not matter —
   just build from inside the directory.
2. `dotnet workload install maui-android` (run once; downloads ~1 GB of MAUI 8 + android
   34 packs, user-scope, no admin).
3. A JDK 11+ (17 also works). Either set `JAVA_HOME`, or let a `Directory.Build.props`
   pointing at it do it (this repo's copy is machine-specific — edit it if your JDK
   lives elsewhere).
4. An Android SDK with platform `android-34` or newer and matching build-tools. Any of:
   - the Visual Studio "Mobile development with .NET" component,
   - Android Studio's SDK (usually `%LOCALAPPDATA%\Android\Sdk`),
   - or let .NET install one user-scope on first build:
     ```
     cd src\Tiara.Mobile
     dotnet build -c Release -t:InstallAndroidDependencies -p:AcceptAndroidSDKLicenses=true -p:AndroidSdkDirectory=C:\AndroidSDK
     ```
   If it is not in one of the usual locations, set the `AndroidSdkDirectory` environment
   variable (or edit `Directory.Build.props`) to its path. adb comes with it
   (`platform-tools\adb.exe`).

### Build the APK

```
cd src\Tiara.Mobile
dotnet build -c Release
```

The signed APK lands at

```
src\Tiara.Mobile\bin\Release\net8.0-android\com.tiara.mobile-Signed.apk
```

(~52 MB — it carries all four ABIs. For a typical arm64 phone you can halve it with
`dotnet build -c Release -p:RuntimeIdentifiers=android-arm64`, producing
`com.tiara.mobile-arm64-Signed.apk`.) It is **debug-signed** (standard debug keystore),
needs **no permissions and no network** — the game is fully offline.

### Install on the phone — path A: USB + adb

1. On the phone: Settings → About → tap "Build number" 7 times (enables Developer
   options), then Settings → Developer options → enable **USB debugging**.
2. Connect the phone via USB; accept the "allow USB debugging" prompt.
3. From the repo root:
   ```
   "C:\Program Files (x86)\Android\android-sdk\platform-tools\adb.exe" install -r src\Tiara.Mobile\bin\Release\net8.0-android\com.tiara.mobile-Signed.apk
   ```
   (`-r` replaces an earlier install; `adb devices` lists connected phones.)
4. Launch "TIARA" from the app drawer.

### Install on the phone — path B: copy the APK, no USB tooling

1. Copy `com.tiara.mobile-Signed.apk` to the phone any way you like (USB drive mode,
   cloud drive, messenger to yourself…).
2. Open it from the Files app. Android will ask to allow installing unknown apps for
   that Files app — allow it, then confirm Install.
3. Launch "TIARA" from the app drawer. (Play Protect may warn about unverifiable
   developers — "Install anyway"; the APK is the one you just built.)

### Manual checklist after installing

- [ ] Launch: the board appears after a moment ("Composing new dictionary…" on first run).
- [ ] Tap a tile: it highlights gold and its four neighbors get outlines; tap a neighbor:
      the two tiles swap (word found: removal flash + falling tiles + new letters;
      no word: the swap slides back).
- [ ] Swipe a tile up/down/left/right onto its neighbor: same as the two-tap swap.
- [ ] Tap anywhere while a cascade animates: it fast-forwards to the end.
- [ ] Score counts up after a move; a multi-wave cascade shows "COMBO ×N" and the golden
      word popups; the words of the last combo are listed under the board.
- [ ] Shuffle: letters re-deal and any accidental words auto-clear.
- [ ] Hint: a valid swap's two tiles pulse; on a dead board the "No moves left" line
      turns red.
- [ ] Settings: change board size or word list → Apply → a fresh round starts under the
      new settings; kill the app and relaunch — the settings (and best score) survived.
- [ ] Beat your best score: the "NEW BEST!" banner appears and Best updates.
