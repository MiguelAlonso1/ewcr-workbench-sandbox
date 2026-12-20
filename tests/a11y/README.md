# Accessibility tests (WCAG 2.2 AA)

```powershell
cd tests/a11y; npm ci; cd ../..
dotnet build DevHost
node tests/a11y/run-a11y.mjs            # writes tests/a11y/RESULTS.md, exit code 1 on any failure
node tests/a11y/run-a11y.mjs --only detail   # one group of views
```

The runner starts a private copy of the DevHost build on port 5330, with its own empty data folder. It then checks 14 views, covering every page, each request-detail tab, the phone navigation drawer and the editor dialog. Each view is checked in light and dark mode, at 1280 × 800 and at 320 × 640. The 320 px width is the WCAG reflow width, the same as 1280 px at 400 % zoom.

| Check | Standard |
|---|---|
| axe-core (Deque), pinned in `package-lock.json`: every automated WCAG 2.0/2.1/2.2 A and AA rule, including text contrast 1.4.3, names and roles 4.1.2, labels, and target size 2.5.8 | WCAG 2.2 AA. Failures fail the run; axe best-practice rules are reported as warnings. |
| Reflow: no horizontal page scrolling at 320 px | 1.4.10 |
| Non-text contrast: field outlines, icons and switch tracks reach 3:1 against what is behind them | 1.4.11 |
| Text spacing: nothing is cut off with line height 1.5, letter spacing 0.12 em, word spacing 0.16 em, paragraph spacing 2 em | 1.4.12 |
| Focus visible: every control reached with Tab changes appearance when focused | 2.4.7 |
| Readability: AAA contrast (7:1) and text under 12 px | Information only |

Automated checks find only part of WCAG issues. Before a release, do a manual pass with:

- NVDA or Narrator in the desktop app;
- 400 % zoom;
- Windows contrast themes.
