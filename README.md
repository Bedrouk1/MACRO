# BEDROUK Macro Studio

**Version 1.2.0 · Windows x64 · C# / WPF · .NET 10 LTS**

BEDROUK Macro Studio is a local Windows desktop utility for repeatable mouse and keyboard input. This release keeps the existing dark-neon interface and three original modules, while adding persistent workspace features and a more isolated Auto Clicker timing loop.

> Automation should only be used in applications and environments where it is permitted. Some games, services and applications explicitly prohibit automated input.

## Modules

### Auto Clicker

- Left, right and middle mouse button support.
- Configurable click interval, press duration, start delay and optional maximum click count.
- Unlimited mode when maximum clicks is `0`.
- Pause / Resume between completed clicks, and immediate Stop.
- Live click count, average clicks per second (CPS), elapsed run time and running state; long-running counters use 64-bit click counts and elapsed time does not wrap at 24 hours.
- A monotonic `Stopwatch` deadline schedule. When the system misses a slot, the scheduler skips missed slots instead of sending a catch-up burst.
- A short-lived 1 ms Windows timer-resolution request while timed macros run. It is balanced on normal completion, cancellation and exceptions. This can improve timer granularity, but Windows scheduling and the target application still determine actual input timing.

### Hold Key

- Select a key from the key box or quick-pick buttons.
- Keeps one selected key down until released.
- Function keys F1–F12 are reserved for global shortcuts.

### Farming Mode

- Holds the left mouse button and a configurable forward key.
- Optional alternating left/right movement keys.
- Configurable side-sweep duration and start delay.
- Always attempts to release tracked inputs on Stop, Emergency Stop, cancellation and normal app shutdown.

## Workspace

The dashboard shows live engine state, session runtime, session activation and farming-sweep counts, configured shortcut badges, and a recent-activity preview. The sidebar opens the main modules and the workspace pages:

- **Settings:** Midnight / Obsidian appearance, Violet / Cyan / Emerald / Rose accent, English / Persian translations and right-to-left layout, and editable global F1–F12 shortcuts.
- **Profiles:** create from current settings, apply, update, rename, duplicate, delete, import JSON and export JSON. At least one profile must remain.
- **Activity Log:** persistent timestamped entries, category filter, text search, clear and export.
- **Help:** quick start, safety and troubleshooting notes.
- **About:** application version and technology details.

Settings and profiles are saved as JSON. Writes use a temporary file followed by an atomic replacement where supported. Activity entries are appended to a JSON Lines file and the active log is rotated after it grows beyond approximately 2 MB. The Activity Log can read and export both the active segment and the retained previous segment.

## Global shortcuts

Default shortcuts:

| Shortcut | Action |
|---|---|
| F6 | Start / stop Auto Clicker |
| F7 | Hold / release selected key |
| F8 | Emergency Stop / release tracked inputs |
| F9 | Start / stop Farming Mode |

Shortcuts can be changed in **Settings**. The app checks for duplicates within its own configuration and records a warning if Windows cannot register a shortcut because another application already owns it. An unavailable global shortcut does not disable the on-screen control.

## Input safety and timing notes

- Only one macro module can run at a time.
- Emergency Stop cancels active macros and asks the input engine to release every key and mouse button tracked by this process.
- Failed releases remain tracked so a later emergency-release attempt can retry them. The activity log records when Windows does not confirm a release.
- The Auto Clicker uses a background task; progress is sent to the WPF dispatcher at a limited update rate rather than updating the UI for every click.
- Timing values are target values, not guarantees. Windows scheduling, system load, timer resolution, USB polling and the target app can introduce variation. The displayed CPS is an observed average for the run, including time spent paused.
- If the target app runs elevated, Windows may require this app to run at the same privilege level.
- A global emergency shortcut is best-effort: Windows can reserve shortcuts or another app may own the chosen key. The visible Emergency Stop button remains available while the app is open.

## Local data location

The app stores user data under:

```text
%LOCALAPPDATA%\BEDROUK\Macro Studio\
```

Files:

- `settings.json` — appearance, language, shortcuts and active profile.
- `profiles.json` — saved macro profiles.
- `activity.jsonl` — persistent activity history.
- `activity.previous.jsonl` — previous activity-log segment after rotation.
- `crash.log` — diagnostic details for an unhandled WPF dispatcher exception.

No login, server or Python installation is needed for the core functionality.

## Build locally on Windows

Requires the **.NET 10 SDK** and Windows desktop targeting pack. From this directory:

```powershell
python scripts/verify_project.py

dotnet restore BedroukMacroController.csproj
dotnet publish BedroukMacroController.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:PublishTrimmed=false `
  -o publish
```

The result is `publish/BEDROUKMacroStudio.exe`. The self-contained release includes the .NET runtime, so the target Windows PC does not need a separate .NET or Python installation.

## GitHub Actions release

The repository contains:

- `.github/workflows/build-exe.yml` — validates project structure, publishes a self-contained Windows x64 executable and packages a portable ZIP artifact on pushes to `main` / `master` or manual workflow dispatch.
- `.github/workflows/release.yml` — publishes the executable and portable ZIP to a GitHub Release when a `v*` tag is pushed.

The portable ZIP contains the EXE, README and release notes. No installer is included in this release. The application is not code-signed, so Windows SmartScreen may show a warning.

## Validation status

The source package includes `scripts/verify_project.py`, which checks XAML XML structure, named controls, event-handler wiring, required files, target framework and key workflow/persistence paths. It is a structural check only; it does not compile or launch WPF.

The development environment used to prepare this source package did not have the .NET SDK or Windows runtime. Therefore, an actual Windows build, EXE launch, SendInput behavior, DPI checks, global-hotkey checks and long-duration input tests have **not** been claimed as passed. GitHub Actions is configured to perform the Windows publish when the project is pushed to the repository.

## Update checking

The project has release packaging and tagged GitHub releases. An in-app update checker is not enabled yet because this source package does not identify a verified canonical public release repository or update-feed endpoint. Configure that endpoint before enabling network update checks; do not trust arbitrary update URLs or install unsigned updates automatically.
