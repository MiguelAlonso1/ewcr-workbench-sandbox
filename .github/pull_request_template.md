## Summary

<!-- What changed and why. -->

## Linked issue

<!-- Fixes #123, or "none". -->

## Tests

- [ ] Unit tests: `dotnet test tests/Checks`
- [ ] Accessibility suite: `node tests/a11y/run-a11y.mjs` (UI changes)
- [ ] Break suite (UI or data handling changes)
- [ ] Isolated SQL tests, only if SQL code was touched (never against production ACRS or ERNIE)
- [ ] Manual check, described below

<!-- How you checked it by hand, and on which Windows version. -->

## Changelog

- [ ] I added a line to `CHANGELOG.md`, or this change needs none

## Screenshots

<!-- Required for UI changes: before and after, light and dark. -->

## Data safety

- [ ] No secrets, certificates (.pfx), real server or database names, or personal data are in this change, including test data, logs and screenshots
