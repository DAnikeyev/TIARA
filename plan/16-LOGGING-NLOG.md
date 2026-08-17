# Step 16 — Crash/Error Logging (NLog) + Troubleshooting Docs

**Depends on:** Step 15. **Goal:** every crash and handled error lands in a rotating log file, and the README documents where the logs are and how to get debug detail for bug reports.

> NOTE: the request said "NUNit"; NUnit is a unit-test framework and cannot capture
> runtime crashes. This step uses **NLog** (the standard .NET logging library), which
> matches the intent. If NUnit was genuinely meant for something else, revisit.

## Tasks

1. **NLog wiring** (Tiara.App only — Tiara.Core stays dependency-free):
   - Add the `NLog` NuGet package (repo `NuGet.config` already pins nuget.org; network restore required).
   - `nlog.config` shipped with the app (`CopyToOutputDirectory=PreserveNewest`): file target at `%AppData%/Tiara/logs/tiara.log` (rolling by day, keep ~14 files), layout `longdate|level|logger|message|exception:format=tostring`. Root rule: `Info` by default; a documented `TIARA_LOG_LEVEL` env-var (or config edit) raises it to `Debug`/`Trace`.
2. **Global exception hooks** in `App`:
   - `DispatcherUnhandledException` → log error with exception + mark handled where survivable (show the existing error MessageBox, keep the app running); if the window itself is broken, crash after `LogManager.Flush()`.
   - `AppDomain.UnhandledException` → log fatal, flush, then let the process die.
   - `TaskScheduler.UnobservedTaskException` → log warn, set `Observed`.
3. **Log points** (keep few and meaningful): startup info (version, .NET, config path, dictionary path + word count, seed), compose/settings failures (the existing `ShowGameError` path logs the exception), `RestartRound`/hint dead-board events at debug level, window close (final score, best). No per-tile/per-move spam at Info.
4. **README — "Troubleshooting & logs" section**: exact log path, how to open it fast (e.g. `Win+R → %AppData%\Tiara\logs`), how to enable debug logging, and what to attach when reporting a problem (log file + steps + settings).

## Constraints

- No Tiara.Core changes; no behavior changes beyond logging (error dialogs still appear exactly as before).
- Log writes must never crash the app (wrap flush in try/catch on shutdown paths).

## Checkpoint

- `dotnet build Tiara.sln` → 0 errors; `dotnet test` → 96/96.
- Headless harness (temporary, outside repo, deleted after; AppData backup/restore): assert the log file is created at startup; a forced compose failure (missing word list) produces an Error entry containing the exception text; a thrown dispatcher exception is captured by the hook (logged, marked handled, app continues — verify via a canary invoked after); raising the level via env var makes Debug entries appear; README section exists (grep).
- Manual (human, later): crash a copy of the app (e.g. corrupt config) and check the log.

Commit: `step 16: nlog crash & error logging`
