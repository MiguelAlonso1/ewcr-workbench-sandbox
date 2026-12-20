# Windows handoff for Claude Code

Continue on `mudblazor-refactor`. This follow-up covers [3c47575](https://github.com/MiguelAlonso1/ewcr-workbench-sandbox/commit/3c47575) plus the installer, test-runner and Windows file-drop fixes in this branch. Read [review sections 5, 8 and 11](REVIEW-mudblazor-refactor.md) and [decisions W1–W3](../tests/fixtures/contracts/assumptions.md#8-live-acrs-writes-workbench-editing) before editing. The original product specification is outside the repository.

## Windows file-drop fix in 1.1.3.1

The initial WebView2 test injected events inside Chromium, bypassing Windows hit testing. At 175% scaling, native drags missed the upload input. The WinUI host now explicitly enables WebView2 file drops. The executable manifest declares per-monitor DPI awareness so Windows and the web view agree on pointer coordinates.

An isolated Windows build accepted a native OLE file drag from a separate WinForms process at the center of the card and two files near its edge. Reopening EWCR 90012 preserved the first file. Test files were removed. The signed MSIX upgraded the pilot from 1.1.2.1 to 1.1.3.1 and the running window reported 168 DPI at 175%. Still check the installed app directly from Explorer and across monitors.

## Start here

1. **Make the LocalDB tests reproducible.** The existing sandbox had 159 requests and lacked EWCR 90021. The fixture ID assertion failed. Preserve the user's database. Add an opt-in isolated fixture configuration for `tests/SqlChecks` and integrated authentication for disposable LocalDB write tests in `tests/Checks/SqlWriteChecks.cs`. Preserve the SQL login path. Prove the tests can run twice against fresh fixtures and clean up only databases they create.
2. **Keep live editing gated on W3.** Verify the real ACRS milestone and history columns, lengths, keys and ID allocation with the schema owner before live writes. Mock tests cannot establish those details. See [known gaps](REVIEW-mudblazor-refactor.md#5-pending-and-known-gaps).
3. **Repeat the full break suite on Windows** with the cleanup fix. Check process exit and temporary directory removal in addition to case verdicts. Use a free port. Review [test commands](REVIEW-mudblazor-refactor.md#11-test-plan-for-a-reviewing-agent).

## Changes and evidence

| Area | Verified outcome |
|---|---|
| Installer | PowerShell treated the archive variable and the Zip switch as the same name. Renaming the variable fixed the post-build failure. A second build reused the old MSIX version. The build now refreshes the manifest timestamp and checks the packaged version before publication. Signed builds passed with and without the portable ZIP. |
| Installation | Installed 1.1.0.1 locally. Registered 1.1.1.1 on a same-PC SMB share, published 1.1.2.1, launched from Start and selected **Finish Updating**. Both the Windows package and running executable showed 1.1.2.1. See [upgrade steps](INSTALL.md#verifying-an-upgrade). The pilot certificate remains trusted on the test PC. Keep the local test feed available. No signing material is included here. |
| Portable app | The ZIP had 761 entries including the executable. Automated drag events with a real file in the portable WebView2 activated the drop target. The file persisted after reopening EWCR 90012. Browse and removal also worked. Both test attachments were removed. |
| GitHub | With the GitHub CLI excluded from PATH, the signed-in Git Credential Manager test found sandbox PR 1 for EWCR 90012 and no matching PR on status-pages. This exercised authenticated reads through the helper. |
| .NET | DevHost built with zero warnings and errors. Default test run passed 178 and skipped three gated integrations. The authenticated GitHub test ran separately. |
| SQL | Fresh disposable LocalDB fixtures passed 12 comparisons and three SQL checks using temporary test harness changes for the config path and integrated authentication. Those overrides were local only. The temporary databases were removed. No production writes were tested. |
| Accessibility | Edge Chromium and axe-core 4.14.1 reported zero failures in 54 checks. Six landmark warnings affected All Items, Reports and Profile at 320 px in both themes. [Windows accessibility results](../tests/a11y/Windows-results.md) |
| Bad data | [184 distinct results](../tests/break/Windows-results.csv) include 171 passes, 13 warnings about unusable request data and zero case failures. Eight parallel runs each saved results before reporting EPERM during cleanup. The runner now waits for server exit and retries file locks. The focused rerun passed the clean baseline, produced the expected missing-table warning and exited successfully. Old temporary folders may remain. |

## Further checks before rollout

- Test a clean second PC, standard-user access to a team share, background updates without interaction, uninstall and data retention. Verify the portable ZIP after extraction on a clean machine. Use managed signing for rollout. The pilot build lacked optional debug symbols.
- Drag files from Explorer into the installed MSIX. Verify full-card targeting, multiple files, persistence, removal and isolation between requests.
- Check GitHub signed-out behavior in a disposable profile and organization SSO with an authorized account. Verify classic Outlook with a controlled mailbox and approved recipients. Confirm ACRS and Workbench URL templates.
- Investigate the mobile landmark warnings and long report cards. Check keyboard dialogs, Narrator or NVDA, high contrast and 400% zoom. Recheck sample edit recovery and recipient resolution as described in section 11.
