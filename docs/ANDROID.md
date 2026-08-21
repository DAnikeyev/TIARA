# The Android app — build, run, release

`src/Tiara.Mobile` is a .NET MAUI app (single TFM `net8.0-android`, C# UI, no XAML)
that plays the same word-trail game as the WPF app — it references **Tiara.Core
unchanged** (engine, smart drop, dictionary — everything) and re-implements the few
app-side pieces (composition, config/best-score/ui-state stores) that live in the WPF
project and cannot be referenced from a phone target. The word lists and
`gameconfig.default.json` are bundled inside the APK and copied into the app's private
data directory on first launch; config, best score and the round summary persist
there. The phone and the PC are completely independent installs: separate best
scores, separate settings.

The project deliberately lives in its own `src/Tiara.Mobile/Tiara.Mobile.sln` and is
**not** part of `Tiara.sln`, so the main solution keeps building on machines without
any Android toolchain — `dotnet build Tiara.sln` never needs a JDK, an Android SDK or
MAUI. How the two views stay in sync around the shared engine:
[`MAINTAINING-VIEWS.md`](MAINTAINING-VIEWS.md).

## Prerequisites — this machine (as of 2026-08-22)

Nothing to install; the build works from the project's own directory:

- .NET SDK 8.0.314 (also 7/9/10 installed; `src/Tiara.Mobile/global.json` pins 8.0.3xx).
- .NET android workloads for the .NET 8 band: `android` (via VS 17.14) and
  `maui-android` 8.0.3 (user-scope, installed with `dotnet workload install maui-android`).
- JDK 11 at `C:\Program Files\Microsoft\jdk-11.0.16.101-hotspot`.
- Android SDK at `C:\Program Files (x86)\Android\android-sdk` (platforms 34/35,
  build-tools, platform-tools incl. adb).
- `src/Tiara.Mobile/Directory.Build.props` points the build at exactly these JDK/SDK
  locations (with `Exists()` guards so it is a no-op elsewhere). The copy of
  `NuGet.config` in `src/Tiara.Mobile` keeps machine-wide NuGet mirrors out of the restore.

## Prerequisites — fresh machine

1. .NET 8 SDK (8.0.3xx band). **Why not the .NET 10 CLI?** .NET 10 refuses
   `net8.0-android` builds — it EOL-pins the TFM to API level 21, for which no
   reference assemblies ship. `global.json` in `src/Tiara.Mobile` pins the 8.0.3xx
   band, so just build **from inside that directory**; a build from elsewhere fails
   immediately with a message pointing here.
2. `dotnet workload install maui-android` (run once; ~1 GB of MAUI 8 + android packs,
   user-scope, no admin).
3. A JDK 11+ (17 also works): set `JAVA_HOME`, or edit
   `src/Tiara.Mobile/Directory.Build.props` to its location.
4. An Android SDK with platform `android-34`+ and matching build-tools — Visual
   Studio's "Mobile development with .NET" component, Android Studio's SDK
   (`%LOCALAPPDATA%\Android\Sdk`), or let .NET install one user-scope:
   ```
   cd src\Tiara.Mobile
   dotnet build -c Release -t:InstallAndroidDependencies -p:AcceptAndroidSDKLicenses=true -p:AndroidSdkDirectory=C:\AndroidSDK
   ```

## Build the APK

```
cd src\Tiara.Mobile
dotnet build -c Release
```

The **debug-signed** APK (installs directly, needs no permissions, fully offline)
lands at:

```
src\Tiara.Mobile\bin\Release\net8.0-android\com.tiara.mobile-Signed.apk
```

(~55 MB — it carries all four ABIs.) For a typical arm64 phone, halve it with the
project's `Abi` switch:

```
dotnet build -c Release -p:Abi=arm64
```

→ ~22 MB, same location; rename it (`com.tiara.mobile-arm64-Signed.apk`) before
building the universal one again, or the universal build overwrites it. The `Abi`
switch exists because passing `-p:RuntimeIdentifiers=android-arm64` on the CLI sets
the property *globally* — it flows into the referenced plain-net8.0 Tiara.Core and
breaks its build; the csproj-local switch applies only to the app project.

## Install on the phone

**Path A — USB + adb** (developer-friendly; replaces the app in place, keeps data):

```
"C:\Program Files (x86)\Android\android-sdk\platform-tools\adb.exe" install -r <path-to-apk>
```

(USB debugging must be on; `adb devices` should list the phone.)

**Path B — copy the APK** (no cable): send/share the APK to the phone (drive, chat,
mail), open it from the Files app, and allow "install from unknown sources" when
Android asks. Because the APK is debug-signed (not from a store), Android shows one
confirmation — that is expected.

First launch unpacks the bundled dictionaries (~72k-word game list by default) into
the app data directory; the loading overlay covers the one-time copy.

## Make a release

```
cd src\Tiara.Mobile
dotnet build -c Release -p:Abi=arm64
move bin\Release\net8.0-android\com.tiara.mobile-Signed.apk <release>\Tiara-android-arm64.apk
dotnet build -c Release
move bin\Release\net8.0-android\com.tiara.mobile-Signed.apk <release>\Tiara-android-universal.apk
```

Ship the `Tiara-android-arm64.apk` to phones (and keep the universal one for
emulators/odd ABIs) together with the install instructions from the previous
section — `release/Android-INSTALL.md` in the repo carries a copy-paste version for
end users. The `release/` directory is git-ignored by repo convention: releases are
built artifacts, the instructions live in the repo.

For store-style distribution, sign with a private keystore instead of the debug one:

```
dotnet build -c Release -p:AndroidKeyStore=true -p:AndroidSigningKeyAlias=tiara ^
  -p:AndroidSigningKeyPass=<pass> -p:AndroidSigningStorePass=<pass> ^
  -p:AndroidSigningStoreFile=C:\path\to\tiara.keystore
```

(Generate the keystore once with
`keytool -genkeypair -v -keystore tiara.keystore -alias tiara -keyalg RSA -keysize 2048 -validity 10000`.)

## Testing on the emulator

```
dotnet build -c Debug
"C:\Program Files (x86)\Android\android-sdk\platform-tools\adb.exe" install -r bin\Debug\net8.0-android\com.tiara.mobile-Signed.apk
```

Any x86_64 emulator image works with the universal APK. The trail input
(press-drag-release) maps directly to mouse press-drag-release in the emulator.
