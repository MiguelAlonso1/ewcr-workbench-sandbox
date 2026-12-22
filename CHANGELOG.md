# Changelog

Newest first. Package versions are `<version>.1`, for example 1.1.8 is installed as 1.1.8.1. Release steps are in [docs/RELEASE.md](docs/RELEASE.md).

## [1.1.9] - 2026-12-21 (unreleased)

### Added
- Create local sandbox on Connections: two new LocalDB databases, a local Git repository for code evidence and `sandbox.json`. It refuses if a sandbox exists, and on failure drops only what it created.
- Setup check in Diagnostics for Git, the GitHub CLI, LocalDB, classic Outlook, the data folder and email link templates, with a one-line fix for each. Check sign-in makes one authenticated GitHub request.
- Email link settings on Profile, with validation, a live preview and a save that keeps other settings.
- `packaging/Uninstall-Workbench.ps1`: removes the package, and optionally data (backed up first), the certificate and a portable folder. It never drops databases.
- Installer warnings, after installing, for missing Git, LocalDB, classic Outlook and GitHub sign-in.
- First-time setup checklist and Uninstall section in `docs/INSTALL.md`.

### Changed
- Connections text says GitHub uses Git Credential Manager first, then the GitHub CLI.
- Connections section headings are `h2`.

### Fixed
- Reports: a saved report definition that listed a field twice ended the Blazor circuit. Each field now shows once, and Reports warns "Field listed more than once".
- The desktop page has a title for screen readers.

## [1.1.8] - 2026-12-21

### Fixed
- Retry now reloads the saved connection settings, never the failed attempt.
- Break runner: each case has a time limit (`--case-timeout`, default 180 s), and the Reports steps wait for the toolbar and View menu.

## [1.1.7] - 2026-12-21

### Added
- `EWCR_DATA` moves all app data to another folder, so test runs never touch the real one. Both browser runners use it.

### Changed
- Reports results tab redesigned: one toolbar (Search, Filters, View, Layout, Export), a filter sheet, removable chips for every applied filter, and one View menu.
- Request editor is 600 px wide with two columns, and full screen on phones.

### Fixed
- The ERNIE line in `events.jsonl` no longer repeats the ACRS error; each source logs its own reason.
- `Build-Installer.ps1` lost its `-Output` default under `powershell -File`.
- Break runner skips the Reports toolbar steps when the field catalog is unusable.

## [1.1.6] - 2026-12-20

### Fixed
- The installed MSIX showed "ACRS unavailable" while the portable build worked (LocalDB error 575). The Workbench now finds the LocalDB pipe itself, starts the instance if stopped, and runs `SqlLocalDB` outside the package, so the installed and portable builds share one instance.
- One notice per connection failure, with an unavailable panel, Retry and a LocalDB panel in Diagnostics.
