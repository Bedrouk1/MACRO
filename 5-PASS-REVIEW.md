# Five-pass engineering review — BEDROUK Macro Studio 1.2.0

This file records the current source review. The previous 1.1.0 review notes are superseded by this implementation report.

## Pass 1 — Architecture
- Kept the existing WPF application and the original Auto Clicker, Hold Key and Farming Mode modules.
- Added `AppDataService` for settings, profiles and activity history, stored under the current user's LocalAppData.
- Kept Win32 input operations behind `InputEngine` and moved the Auto Clicker timing loop off the WPF dispatcher.
- Added a disposable timer-resolution scope and an explicit application shutdown path.

## Pass 2 — UI and UX
- Added the Settings, Profiles, Activity Log, Help and About workspace pages.
- Added a recent-activity preview to the dashboard and dynamic badges for configured global shortcuts.
- Added theme, accent and English/Persian direction options; the management workspace shares the application theme resources.
- Added validation and confirmation around profile actions and destructive log/profile operations.

## Pass 3 — Functionality
- Added persisted settings and profile CRUD with JSON import/export.
- Added editable F1–F12 global shortcuts, duplicate validation and Windows registration-failure logging.
- Added timestamped activity records, category filtering, search, clear, export and one archived log segment.
- Added Auto Clicker Pause/Resume, click count, observed average CPS and elapsed time.

## Pass 4 — Stability and input safety
- Uses monotonic `Stopwatch` deadlines for click scheduling and skips missed intervals rather than issuing catch-up bursts.
- Uses a worker task for the click loop and throttles UI progress updates.
- Retains input tracking if Windows does not confirm a release, allowing a later retry.
- Cancels active macros and attempts input release during Emergency Stop, application shutdown and unhandled dispatcher exceptions.
- Sanitizes persisted profile values and validates imported profiles before adding them.

## Pass 5 — Build, CI and release
- Targets .NET 10 LTS for Windows x64.
- Adds a dependency-free Python structural verification script.
- Adds GitHub Actions workflows for Windows self-contained single-file publishing and tagged portable releases.
- Documents setup, use, limitations and acceptance tests in the README and Persian guide.

## Verification boundary
The structural validation script has been run successfully in the authoring environment. The environment does not include the .NET SDK, MSBuild, a C# compiler or Windows WPF runtime, so compilation, executable launch, actual input injection and interactive UI behavior have not been verified here. See `FINAL_REVIEW.md` for the precise test boundary and Windows acceptance checklist.
