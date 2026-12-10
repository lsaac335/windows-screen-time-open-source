<div align="center">

# ScreenTime for Windows

**A local-first, privacy-respecting, production-grade Windows screen time tracker**

[简体中文](README.md) | [English](README.en.md)

[![Release](https://img.shields.io/github/v/release/lsaac335/windows-screen-time-open-source?label=Release&color=4F5CE0)](https://github.com/lsaac335/windows-screen-time-open-source/releases/tag/v0.8.0)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6)](https://github.com/lsaac335/windows-screen-time-open-source/releases/tag/v0.8.0)
[![Runtime](https://img.shields.io/badge/.NET-Desktop%20Runtime%208%2B-512BD4)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![UI](https://img.shields.io/badge/UI-English%20%7C%20%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-7C8AFF)](#core-features)
[![Dependencies](https://img.shields.io/badge/Third--Party%20NuGet-0-34D399)](THIRD-PARTY-NOTICES.md)
[![License](https://img.shields.io/badge/License-MIT-34D399)](LICENSE)

[Download for Windows x64 (v0.8.0)](https://github.com/lsaac335/windows-screen-time-open-source/releases/tag/v0.8.0) · [English User Guide](docs/USER_GUIDE.en.md) · [Contributing](CONTRIBUTING.md) · [Issues](https://github.com/lsaac335/windows-screen-time-open-source/issues)

</div>

---

![ScreenTime v0.7.0 dashboard illustration showing screen-on time, 30-day selector, category breakdown bar, and app ranking](docs/images/overview.svg)

*Note: Illustration with sample data. Starting in **v0.7.0**, ScreenTime includes built-in **English / Simplified Chinese** instant language switching in Settings.*

---

## Why ScreenTime?

| Pillar | What Makes ScreenTime Different |
|---|---|
| **Zero Surveillance** | 100% local, no accounts, zero network traffic at runtime; **never reads** window titles, URLs, chat content, screenshots, or keystrokes |
| **Honest Metrics** | Strictly separates **Screen-on / Foreground / Active / Multi-Window Visible** time on a dedicated STA thread with monotonic clocks |
| **Polished Native UX** | Obsidian light & dark themes following Windows automatically, themed dialogs & non-blocking toasts, customizable desktop widget, built-in **English & Chinese UI** |
| **Built to Last** | Silent shutdown/sign-out flush, transient file-lock retries, non-destructive corrupt-file quarantine, one-click `.zip` backup/restore, zero third-party NuGet dependencies |

---

## Table of Contents

- [Core Features](#core-features)
- [Understanding the Metrics](#understanding-the-metrics)
- [Keyboard Shortcuts](#keyboard-shortcuts)
- [Quick Start & Upgrading](#quick-start--upgrading)
- [Data Storage, Backup & Privacy](#data-storage-backup--privacy)
- [Architecture & Project Structure](#architecture--project-structure)
- [Build & Validation](#build--validation)
- [Version Highlights & Current Limits](#version-highlights--current-limits)
- [Contributing & License](#contributing--license)

---

## Core Features

![Illustration of multi-metric category analytics, dark/light desktop widget, and local privacy/backup](docs/images/features.svg)

### 1. Visual Analytics & Minimalist UX

- **Daily, 7-Day & 30-Day Views**: Switch effortlessly between **Today, Yesterday, any date, Last 7 Days, and Last 30 Days**. Multi-day views compute **daily active averages** along with **weekday vs. weekend comparisons**.
- **Smart App Categories & Hidden List**: Automatically classifies apps into 6 categories (**Development, Productivity, Communication, Browsing, Entertainment, Other**) with a color-coded category breakdown bar on Overview and a category filter on Apps. Override any app's category or hide it from rankings in its detail dialog without deleting raw history.
- **Native Theme Consistency & Bilingual UI**: Automatic Windows light/dark theme following via native notifications (zero polling), unified rounded themed dialogs and bottom toast notifications replacing legacy white system message boxes, and instant **English / Simplified Chinese** switching with no restart.

### 2. Multi-Metric Precision Tracking

- **Independent STA Collection Thread**: Listens to WinEvent foreground transitions with original event timestamps and 1-second reconciliation so UI work never stalls timing.
- **Elevated Process & UWP/MSIX Support**: Uses a bounded `Toolhelp32` process snapshot fallback under standard `asInvoker` privileges to identify elevated apps (reducing "Unknown App" entries), and extracts localized UWP/MSIX names and crisp icons asynchronously via `IShellItem` / `IShellItemImageFactory`.
- **Configurable Idle Filtering & Per-App Overrides**: Excludes inactivity beyond a chosen threshold (default `5` min; `1 / 3 / 5 / 10 / 15 / 30` min) with per-app overrides or "always count in foreground". Optional opt-in **Media Playback** (lazy-loaded WinRT, no titles/covers) and **XInput Gamepad** (dead-zone filtered) evidence.
- **Multi-Window Visible Time**: Estimates exposed window area in Z-order across split screens and multiple monitors, excluding minimized, occluded, other-virtual-desktop, and overlay windows while merging multiple windows of the same app.

### 3. Customizable Desktop Widget & Gentle Wellness Reminders

- **Taskbar-Free Desktop Widget**: Supports drag-and-remember placement, position lock, independent always-on-top pinning, plus:
  - **Compact / Standard Modes**: Collapse down to a sleek 168px mini card when screen space is tight
  - **Adjustable Opacity**: `100% / 90% / 80% / 70%`
  - **Quick Metric Switch**: Click the widget metric header or right-click menu to cycle **Active / Foreground / Visible**
- **Gentle Wellness Reminders (Opt-In, Non-Intrusive)**:
  - **Continuous Active Break Reminder**: Soft tray notification after `30 / 45 / 60 / 90` minutes of continuous active use; resets automatically after 2 minutes away or locked.
  - **Per-App Daily Soft Limit**: Configure a daily active time reminder (`30 min – 4 hr`) per app in its detail window; triggers once per day without ever killing or blocking apps.

### 4. Production-Grade Reliability & Quiet Background Operation

- **Shutdown Rescue & Local Diagnostics**: Handles `SessionEnding` and `WM_ENDSESSION` to flush final intervals silently before Windows shuts down. Global exception handlers write sanitized, daily-rotated local logs (`data/logs/`) with one-click diagnostics `.zip` export (strictly excluding usage history).
- **Atomic Retry & Non-Destructive Quarantine**: Transient antivirus/sync file locks retry automatically; corrupted daily or settings files are safely moved to `*.corrupt.<timestamp>` so the app never refuses to start and never discards evidence.
- **Lightweight Residency**: Close all windows to release UI views and caches while tracking continues; throttled `runtime-status.json` writes cut background disk I/O by 95%+; minimized windows skip UI repaints.

---

## Understanding the Metrics

Each metric measures a distinct dimension. **Do not add them together:**

| Metric | Definition | Idle Filtered? | Multi-Monitor / Overlap Behavior |
|---|---|---|---|
| **Screen-on time** | Time Windows reports the local session display as on or dimmed (including lock screen) | No | Multiple monitors do not multiply this total |
| **Foreground time** | Time an app holds foreground focus while unlocked and display is on | No (includes idle) | Mutually exclusive (one foreground app at a time) |
| **Active time** | Foreground time minus inactivity beyond the idle threshold (plus optional media/gamepad evidence) | Yes | Mutually exclusive (one foreground app at a time) |
| **Visible time** | Estimated time an app's window is meaningfully exposed on the current desktop while unlocked | No | Same-app windows merge; **different apps can overlap**, so their sum may exceed screen-on time |

---

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl + 1` / `Ctrl + 2` / `Ctrl + 3` | Switch between **Overview / Apps / Settings** |
| `Ctrl + F` | Jump to Apps and focus search box |
| `Ctrl + R` / `F5` | Refresh current statistics |
| `Alt + ←` / `Alt + →` | Previous / Next day |
| `Ctrl + Q` | Save and exit safely |
| `Esc` | Close active detail window or dialog |

---

## Quick Start & Upgrading

### Requirements

- **OS**: Windows 10 (1809+) or Windows 11, x64
- **Runtime**: [.NET 8 Windows Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) or compatible newer version

### Download & Run

1. Download `ScreenTime-v0.7.0-Windows-x64.zip` from the [v0.7.0 release page](https://github.com/lsaac335/windows-screen-time-open-source/releases/tag/v0.7.0).
2. Extract all files into a local folder, **keeping all DLLs and JSON runtime files alongside `ScreenTime.exe`**.
3. Launch `ScreenTime.exe`. Open **Settings → Language** at any time to switch between **English** and **简体中文**.

### Upgrading & Data Portability

- **Upgrading**: Exit the running app from the system tray (optionally create a **Backup (.zip)** in Settings first), replace program files, and **keep your `data` directory** to preserve all history and preferences.
- **Portable & Installed Modes**: Automatically uses local `data/` in portable directories (or when `portable.flag` is present), and falls back cleanly to `%LocalAppData%\ScreenTime\data` if installed under read-only `Program Files`.

---

## Data Storage, Backup & Privacy

- **Configurable Retention**: Detailed hourly/segment records default to **90 days** (`30 / 90 / 180 / 365` days); daily summaries default to **365 days** (`180 / 365 / 730` days or **Keep Forever**).
- **One-Click Backup & Safe Restore (`.zip`)**: Export your full local dataset and preferences to a `.zip` archive. Restoring validates archive integrity against path traversal and snapshots current files to `pre-restore-*` beforehand.
- **CSV Export**: Export daily, 7-day, or 30-day summaries with spreadsheet formula-injection protection (durations in seconds).

---

## Architecture & Project Structure

- **Stack**: C# 10, adaptive `.NET 8 / .NET 6` target framework (`RollForward=LatestMajor`), WPF UI, WinForms tray icon only, native Win32 / DWM / WTS / Shell / Toolhelp32 / XInput / WinRT APIs.
- **Zero Third-Party NuGet Packages**: Only official Microsoft Windows SDK & CsWinRT components; test harnesses are cleanly excluded from production binaries.

```text
.
├── ScreenTime/                       # Main WPF app & native tracking engine (zero test code in Release)
│   ├── NativeTracker.cs              # Foreground, elevated snapshot, UWP names, display, WTS, power & shutdown
│   ├── TrackingService.cs            # Dedicated STA thread, WinEvent hook & 1s sampling clock
│   ├── WindowVisibilityMonitor.cs & VisibilityGeometry.cs  # Multi-window Z-order occlusion geometry
│   ├── IdleTimeFilter.cs & ActivityEvidence.cs             # Idle splitting, media & gamepad evidence
│   ├── UsageStore.cs & VisibleUsageStore.cs                # Atomic persistence, quarantine, 30-day range & CSV
│   ├── AtomicFile.cs & DataDirectoryResolver.cs            # Retryable atomic writes & portable/install resolution
│   ├── AppLogger.cs & DataBackupService.cs                 # Rotating local logs, diagnostics & backup/restore
│   ├── AppCategoryCatalog.cs & WellnessReminderService.cs  # App categorization & gentle wellness reminders
│   ├── AppIconResolver.cs                                  # Async STA icon extractor for Win32 & UWP apps
│   ├── MainWindow / AppDetailsWindow / WidgetWindow / ThemedDialog
│   └── ThemeManager.cs, SystemThemeMonitor.cs, LocalizationManager.cs
├── tests/CoreTests/                  # Automated core, reliability & product test suite (340+ assertions)
├── tests/DesktopTests/               # Isolated desktop & native theme integration suite
├── docs/                             # User guides, SVG previews & local validation reports
├── build.ps1                         # One-command Release build script
└── CONTRIBUTING.md                   # Bilingual contribution guide
```

---

## Build & Validation

```powershell
# Build Release output into 首版\ScreenTime.exe
.\build.ps1

# Run core, reliability, and feature tests (340 assertions)
dotnet run --project tests/CoreTests/CoreTests.csproj -c Release

# Run cache budget & write-recovery checks
dotnet run --project tests/CoreTests/CoreTests.csproj -c Release -- --check-cache-budget

# Run desktop theme integration checks
dotnet run --project tests/DesktopTests/DesktopTests.csproj -c Release -- --theme-self-test
```

---

## Version Highlights & Current Limits

### Recent Releases

- **v0.8.0**: Dark R1 (Obsidian Graphite) & Light L1 (Porcelain Studio) UI architecture redesign preserving signature indigo-to-cyan data bars; full-height docked navigation rail, asymmetric 3-tile KPI bento row, redesigned floating desktop widget with crisp high-contrast Active Time plate, mini `ActivityRing`, and inline screen/foreground strip, demand-driven Liquid Glass pointer illumination (`PointerGlow`, 0% idle CPU), and refined 3-tile KPI blocks in App Details.
- **v0.7.0**: 30-day monthly view & weekday/weekend averages, smart app categories & breakdown bar, hidden-app list, gentle break reminders & per-app daily soft limits, desktop widget compact mode / opacity / quick metric switch, rounded themed dialogs & non-blocking toasts, one-click `.zip` backup/restore & custom retention, built-in English / Chinese live switching, keyboard shortcuts & per-monitor high-DPI window restoration.
- **v0.6.0**: Silent Windows shutdown/sign-out flush, global crash handlers & rotating local diagnostics bundle, retryable atomic writes & non-destructive corrupt-file quarantine, portable/Program Files storage resolution, elevated process snapshot & UWP icon/name resolution, throttled background status I/O, and clean separation of tests from production binaries.
- **v0.5.3**: Minimalist Obsidian UI, real app icons, and rendering optimizations.
- **v0.5.2**: Refreshed Windows UI, `ActivityRing`, hourly breakdown window, and custom themed tray menu.
- **v0.5.1**: Automatic Windows system theme following (zero-polling native notifications).
- **v0.5.0**: Multi-window visible time tracking, taskbar-free widget, and background-only recording mode.
- **v0.4.0**: On-demand dashboard creation/disposal, bounded history/icon caches, opt-in media & XInput gamepad evidence.
- **v0.3.0**: Independent STA sampler, original WinEvent timestamps, dual active/foreground metrics, and per-app idle rules.

### Current Scope & Limits

- No forced app blocking or screen locking (reminders are strictly gentle and opt-in).
- No browser domain or tab-level tracking (window titles and URLs are never read).
- No accounts or cloud sync (use local `.zip` backups to migrate across machines).
- No signed MSI/MSIX installer yet (portable x64 ZIP distribution).

---

## Contributing & License

- **Contributing**: Bug reports, feature ideas, docs, and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md).
- **License**: [MIT License](LICENSE). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for Microsoft runtime notices.
