# Contributing

Thank you for helping. This guide covers how to build the Workbench, how to name branches, what to run before a pull request and what never goes into the repository.

## Get started

1. Clone the repository: `git clone https://github.com/MiguelAlonso1/ewcr-workbench-sandbox.git`
2. Install the .NET SDK version pinned in `global.json`.
3. Install the MAUI Windows workload: `dotnet workload install maui-windows`
4. Run the browser host, which works on any OS: `dotnet run --project DevHost`
5. Run the Windows desktop app (Windows 11 only): `dotnet build Desktop/Desktop.csproj` and launch the output, or use Visual Studio.

Projects: `Core` (logic), `UI` (Blazor components), `Desktop` (MAUI, Windows only), `DevHost` (Blazor Server, cross-platform), and `tests/`. [docs/INSTALL.md](docs/INSTALL.md) covers installing a build and the first-time setup checklist.

## Branches

Create working branches from `mudblazor-refactor`, the default branch. If your clone still opens on `main`, [switch to the application branch](docs/PRODUCTION-HANDOFF.md#existing-clones-on-main) first.

- `feature/<short-name>` for new features
- `fix/<short-name>` for bug fixes
- `EWCR/<5-digit>-<short-name>` for an EWCR work item, for example `EWCR/90001-fix-report-columns`

The app's code-evidence matcher recognises EWCR branches with this rule (from `tests/fixtures/expected/ewcr-matching-cases.json`): optional `origin/`, then `EWCR/`, exactly 5 digits, then the end of the name or a `-` (case-insensitive). `EWCR/90001` and `EWCR/90001-fix-columns` match; `EWCR/9001` and `EWCR/900011` do not. Commit subjects that mention a work item as `EWCR 90001`, `EWCR: 90001` or `EWCR#90001` match too.

## Commits

Use a short subject in the imperative or plain description, with no type prefix, for example `Reports: show each field once` or `Retry loads the saved connection settings`. A `Topic:` lead-in is fine when it helps; do not use `feat:` or `fix:`. Add a body when the reason is not obvious. Do not add AI attribution lines (no `Co-Authored-By` for an AI tool, no "generated with" notes) to commits, pull requests or code comments.

## Pull requests

Target `mudblazor-refactor` for pull requests. The legacy `main` branch contains only the original README. The pull request template lists what to fill in. Keep each pull request to one change, and explain how you checked it.

## Tests to run before a pull request

The full list is in the README test table. On Windows follow [docs/TESTING-WINDOWS.md](docs/TESTING-WINDOWS.md).

- Always: `dotnet build Desktop/Desktop.csproj`, `dotnet build DevHost` and `dotnet test tests/Checks`
- UI changes: the accessibility suite (`node tests/a11y/run-a11y.mjs`, see `tests/a11y/README.md`) and the break suite (`tests/break`). Both need Node, Playwright with Chromium and a built DevHost.
- SQL changes: the opt-in isolated SQL tests in `tests/SqlChecks`, against a throwaway LocalDB or test server only.

CI runs the build and `tests/Checks` on every pull request. Some tests are skipped by design there (live GitHub smoke test, SQL tests, tests that need fake bash scripts on Windows).

## Data safety

- Never commit secrets, tokens, certificates or `.pfx` files.
- Never commit real server names, database names, user names or other personal data, including in tests, logs, screenshots and issue text.
- Use the `EWCR_DATA` environment variable to point the app at a local, disposable data folder when testing.
- Never point tests, or your own experiments, at production ACRS or ERNIE.

## Releases

Maintainers publish a release by tagging `vX.Y.Z`; the steps are in [docs/RELEASE.md](docs/RELEASE.md). Contributors do not tag or bump versions. Add a line describing your change to `CHANGELOG.md` in the unreleased section at the top.

## Reporting bugs and ideas

In the app, use Send feedback. Otherwise open an issue with the bug report or feature request form and include the version and build from About. Do not include secrets or real data.
