# Release notes

## 1.2.0 — Workspace and input-engine upgrade

### Added
- Persistent application settings stored under `%LOCALAPPDATA%\BEDROUK\Macro Studio`.
- Profile creation, apply, update, rename, duplicate, delete, JSON import and export.
- Persistent activity log with timestamps, categories, search, filtering, clear and export, including the retained previous log segment.
- Settings workspace for theme, accent, translated English/Persian UI with RTL, and configurable global function-key shortcuts.
- Help and About workspace pages, plus recent-activity preview on the dashboard.
- Auto Clicker Pause / Resume, live click count, average CPS and elapsed time.
- Runtime display and profile-aware dashboard initialization.
- Windows timer-resolution scope around timed macros.
- Static project verification script and GitHub tagged-release workflow.

### Improved
- Auto Clicker execution moved to a worker task to avoid tying the timing loop to WPF UI rendering.
- Deadline-based scheduling uses `Stopwatch` timestamps and skips missed slots rather than catching up with bursts.
- InputEngine reuses its single-input buffer to reduce per-input array allocations.
- Failed input releases remain tracked for subsequent retries instead of being removed from tracking unconditionally.
- More complete logging for input failures and release failures.
- Profile values and settings are sanitized when loaded.
- Project target upgraded to .NET 10 LTS; published artifact remains self-contained Windows x64.

### Validation caveat
- Structural validation has been run in the authoring environment.
- A Windows/.NET 10 compile and interactive runtime test have not yet been run in that environment.
