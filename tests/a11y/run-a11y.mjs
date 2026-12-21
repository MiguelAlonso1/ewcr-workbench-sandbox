// Accessibility, readability and colour checks for the Workbench UI.
//
//   cd tests/a11y && npm ci
//   node tests/a11y/run-a11y.mjs [--bin DevHost/bin/Debug/net11.0] [--port 5330] [--only regex] [--json out.json] [--report RESULTS.md]
//
// Standard: WCAG 2.2 level AA. Each view is checked in light and dark mode, at 1280x800 and at 320x640
// (the WCAG 1.4.10 reflow width, equal to 1280 px at 400 % zoom).
//
//   axe-core (Deque) .... every automated WCAG 2.0/2.1/2.2 A and AA rule, including text colour contrast
//                         (1.4.3) and target size (2.5.8). Best-practice rules are reported as warnings.
//   1.4.10 Reflow ....... no horizontal page scrolling at 320 px.
//   1.4.11 Non-text ..... field borders, icons and switch/checkbox controls reach 3:1 against their background.
//   1.4.12 Text spacing . no text is cut off when line, letter, word and paragraph spacing are raised.
//   2.4.7 Focus visible . every control reached with Tab shows a visible change when focused.
//   Readability ......... text under 12 px and AAA (7:1) contrast are reported for information; they are not WCAG AA failures.
//
// Exit code 1 when any WCAG AA check fails. Needs dotnet, a built DevHost and the preinstalled Playwright.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const require = createRequire(import.meta.url);
const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) => v.startsWith('--') ? [...a, [v.slice(2), all[i + 1]?.startsWith('--') || all[i + 1] === undefined ? true : all[i + 1]]] : a, []));

let playwright;
for (const p of ['playwright', '/opt/node-tools/node_modules/playwright']) { try { playwright = require(p); break; } catch { } }
if (!playwright) throw new Error('playwright is not installed');
let axeSource;
try { axeSource = fs.readFileSync(require.resolve('axe-core/axe.min.js'), 'utf8'); }
catch { throw new Error('axe-core is missing: run `npm ci` in tests/a11y'); }
const axeVersion = JSON.parse(fs.readFileSync(require.resolve('axe-core/package.json'), 'utf8')).version;

const port = Number(args.port ?? 5330);
const URL = `http://127.0.0.1:${port}/`;
const binSource = path.resolve(args.bin ?? path.join(here, '../../DevHost/bin/Debug/net11.0'));
const reportPath = path.resolve(args.report ?? path.join(here, 'RESULTS.md'));

// Refuse to start when something already answers on the port: the run would silently test that server instead of this build.
try { await fetch(URL); throw new Error(`Port ${port} is already in use; stop that server or pass --port.`); } catch (e) { if (e.message.startsWith('Port ')) throw e; }

// ---- server: a private copy with its own data folder, so the run never touches the user's settings, edits or attachments ----
const work = fs.mkdtempSync(path.join(os.tmpdir(), 'a11y-'));
const bin = path.join(work, 'bin');
fs.cpSync(binSource, bin, { recursive: true });
for (const ext of ['dll', 'pdb', 'deps.json', 'runtimeconfig.json'])
  if (fs.existsSync(path.join(bin, `DevHost.${ext}`))) fs.copyFileSync(path.join(bin, `DevHost.${ext}`), path.join(bin, `A11yHost.${ext}`));
const data = path.join(work, 'data');
fs.mkdirSync(data);
let log = '';
const server = spawn('dotnet', ['A11yHost.dll'], {
  cwd: bin,
  env: { ...process.env, WORKBENCH_URL: URL.slice(0, -1), XDG_DATA_HOME: data, LOCALAPPDATA: data, EWCR_DATA: data, DOTNET_CLI_TELEMETRY_OPTOUT: '1' },
});
server.stdout.on('data', d => log += d); server.stderr.on('data', d => log += d);
const stop = () => { try { server.kill('SIGTERM'); } catch { } };
process.on('exit', () => { stop(); try { fs.rmSync(work, { recursive: true, force: true }); } catch { } });
process.on('SIGINT', () => process.exit(130));
process.on('SIGTERM', () => process.exit(143));
let exited = false; server.on('exit', () => { exited = true; });
let up = false;
for (let i = 0; i < 80 && !up && !exited; i++) { try { up = (await fetch(URL)).ok; } catch { } if (!up) await new Promise(r => setTimeout(r, 500)); }
if (!up) { console.error(log.slice(-2000)); throw new Error(`DevHost did not start on ${URL}`); }

// ---- views ----
const settle = async page => {
  await page.locator('.mud-main-content').waitFor({ timeout: 15000 });
  await page.waitForFunction(() => !document.querySelector('.mud-skeleton, .mud-progress-linear-indeterminate'), null, { timeout: 15000 }).catch(() => { });
  await page.waitForTimeout(600);
};
const openMenuIfPhone = async (page, phone) => {
  if (!phone) return;
  await page.locator('.mud-appbar button[aria-label]').first().click();
  await page.waitForTimeout(400);
};
const nav = (name) => async (page, phone) => {
  await openMenuIfPhone(page, phone);
  await page.locator('.mud-nav-link').filter({ hasText: name }).first().click();
  await settle(page);
};
const detailTab = (tab) => async (page, phone) => {
  await nav('Dashboard')(page, phone);
  await page.locator('[aria-label="Open EWCR 90012"]').first().click();
  await page.getByText('Back to').first().waitFor({ timeout: 10000 });
  await page.locator('.mud-tab').filter({ hasText: tab }).first().click();
  await settle(page);
};
const views = [
  { id: 'dashboard', run: nav('Dashboard') },
  { id: 'all-items', run: nav('All items') },
  { id: 'associated', run: nav('Associated with me') },
  { id: 'peer-review', run: nav('Peer review') },
  { id: 'recent', run: nav('Recently viewed') },
  { id: 'reports', run: nav('Reports') },
  { id: 'diagnostics', run: nav('Diagnostics') },
  { id: 'profile', run: async (page, phone) => { await openMenuIfPhone(page, phone); await page.locator('.account-button').first().click(); await settle(page); } },
  { id: 'detail-overview', run: detailTab('Overview') },
  { id: 'detail-git', run: detailTab('Git') },
  { id: 'detail-timeline', run: detailTab('Timeline') },
  { id: 'detail-attachments', run: detailTab('Attachments') },
  { id: 'nav-drawer', phoneOnly: true, run: async page => { await openMenuIfPhone(page, true); } },
  {
    id: 'editor-dialog', run: async (page, phone) => {
      await nav('Dashboard')(page, phone);
      const toggle = page.locator('.edit-switch-scope input').first();
      if (!(await toggle.isChecked())) await toggle.check({ force: true });
      await page.waitForTimeout(400);
      await page.getByRole('button', { name: 'New request' }).first().click();
      await page.locator('.mud-dialog').first().waitFor({ timeout: 8000 });
      await page.waitForTimeout(700);
    },
  },
].filter(v => !args.only || new RegExp(args.only).test(v.id));

const themes = ['Light', 'Dark'];
const viewports = [{ id: 'desktop', width: 1280, height: 800 }, { id: 'phone-320', width: 320, height: 640, phone: true }];

// ---- in-page custom checks (WCAG criteria axe does not automate) ----
function pageChecks({ phone }) {
  const parse = c => {
    const m = /^rgba?\(([^)]+)\)$/.exec(c?.trim() ?? '');
    if (!m) return null;
    const p = m[1].split(/[\s,/]+/).filter(Boolean).map(Number);
    return { r: p[0], g: p[1], b: p[2], a: p.length > 3 ? p[3] : 1 };
  };
  const over = (top, bottom) => ({ r: top.r * top.a + bottom.r * (1 - top.a), g: top.g * top.a + bottom.g * (1 - top.a), b: top.b * top.a + bottom.b * (1 - top.a), a: 1 });
  const lum = c => { const f = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; }; return 0.2126 * f(c.r) + 0.7152 * f(c.g) + 0.0722 * f(c.b); };
  const ratio = (a, b) => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p); return (x + 0.05) / (y + 0.05); };
  const background = el => {
    const layers = [];
    for (let e = el; e; e = e.parentElement) {
      const s = getComputedStyle(e);
      if (s.backgroundImage !== 'none' && !s.backgroundImage.startsWith('url(')) return null; // gradients: cannot judge
      const c = parse(s.backgroundColor);
      if (c && c.a > 0) { layers.push(c); if (c.a >= 1) break; }
    }
    let base = { r: 255, g: 255, b: 255, a: 1 };
    for (const l of layers.reverse()) base = over(l, base);
    return base;
  };
  const visible = el => { const r = el.getBoundingClientRect(); const s = getComputedStyle(el); return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none' && Number(s.opacity) > 0; };
  const disabled = el => !!el.closest('[disabled], [aria-disabled="true"], .mud-disabled, .mud-input-disabled, .mud-button-disabled');
  const describe = el => {
    const id = el.id ? `#${el.id}` : '';
    const cls = [...el.classList].filter(c => !c.startsWith('b-')).slice(0, 3).map(c => `.${c}`).join('');
    const label = el.getAttribute('aria-label') || el.closest('[aria-label]')?.getAttribute('aria-label') || (el.innerText || '').trim().slice(0, 40);
    return `${el.tagName.toLowerCase()}${id}${cls}${label ? ` "${label.replace(/\s+/g, ' ')}"` : ''}`;
  };
  const out = { reflow: [], nonText: [], smallText: [], measured: 0 };

  // 1.4.10 Reflow: at 320 px the page must not scroll sideways.
  if (phone) {
    const w = document.documentElement.clientWidth;
    if (document.documentElement.scrollWidth > w + 1) {
      const wide = [...document.querySelectorAll('body *')]
        .filter(e => visible(e) && e.getBoundingClientRect().right > w + 1 && !e.closest('table, .mud-table-container, pre, code, [role="grid"]'))
        .filter((e, _, all) => !all.some(o => o !== e && o.contains(e)))
        .slice(0, 6).map(e => `${describe(e)} (right edge ${Math.round(e.getBoundingClientRect().right)} px)`);
      out.reflow.push(`page is ${document.documentElement.scrollWidth} px wide at ${w} px: ${wide.join('; ') || 'no single element found'}`);
    }
  }

  // 1.4.11 Non-text contrast: field outlines, icons, switches and checkboxes need 3:1 against what is behind them.
  const seen = new Set();
  const check = (el, colour, what) => {
    if (!visible(el) || disabled(el)) return;
    const fg = parse(colour); const bg = background(el.parentElement ?? el);
    if (!fg || !bg || fg.a === 0) return;
    out.measured++;
    const r = ratio(over(fg, bg), bg);
    const key = `${what}|${describe(el)}`;
    if (r < 3 && !seen.has(key)) { seen.add(key); out.nonText.push(`${what} ${describe(el)}: ${r.toFixed(2)}:1`); }
  };
  for (const el of document.querySelectorAll('.mud-input-outlined-border')) check(el, getComputedStyle(el).borderTopColor, 'field border');
  for (const el of document.querySelectorAll('.mud-input-underline')) { const s = getComputedStyle(el, '::before'); if (s.borderBottomStyle !== 'none') check(el, s.borderBottomColor, 'field underline'); }
  for (const el of document.querySelectorAll('svg.mud-icon-root')) {
    if (el.closest('.mud-chip, .mud-alert, .mud-badge')) continue; // these sit on their own coloured surface, which axe and the text rule cover
    const control = el.closest('button, a, [role="button"], [role="tab"], label');
    if (!control && el.getAttribute('aria-hidden') === 'true' && !el.closest('.mud-input-adornment')) continue; // decorative icon next to text
    const s = getComputedStyle(el); check(el, s.fill !== 'none' && !s.fill.startsWith('url') ? s.color : s.color, 'icon');
  }
  for (const el of document.querySelectorAll('.mud-switch-track')) check(el, getComputedStyle(el).backgroundColor, 'switch track');

  // Readability (information): text rendered under 12 px.
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  const small = new Set();
  for (let n = walker.nextNode(); n; n = walker.nextNode()) {
    if (!n.textContent.trim() || !n.parentElement || !visible(n.parentElement)) continue;
    const size = parseFloat(getComputedStyle(n.parentElement).fontSize);
    if (size < 12) small.add(`${describe(n.parentElement)} at ${size}px`);
  }
  out.smallText = [...small].slice(0, 15);
  return out;
}

// 1.4.12 Text spacing: apply the WCAG values and look for text that is now cut off.
async function textSpacing(page) {
  return await page.evaluate(async () => {
    const style = document.createElement('style');
    style.id = 'a11y-text-spacing';
    style.textContent = '* { line-height: 1.5 !important; letter-spacing: 0.12em !important; word-spacing: 0.16em !important; } p { margin-bottom: 2em !important; }';
    document.head.append(style);
    await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
    await new Promise(r => setTimeout(r, 150)); // let wrapping and transitions settle before measuring
    const clipped = [];
    for (const el of document.querySelectorAll('body *')) {
      const s = getComputedStyle(el);
      const hides = ['hidden', 'clip'];
      if (!hides.includes(s.overflowX) && !hides.includes(s.overflowY)) continue;
      if (s.textOverflow === 'ellipsis' || el.closest('.visually-hidden, .mud-drawer--closed, .mud-skeleton, svg, .mud-input-slot, input, textarea, .mud-tooltip, .mud-popover:not(.mud-popover-open)')) continue;
      const r = el.getBoundingClientRect();
      if (!r.width || !r.height || s.visibility === 'hidden') continue;
      const hasText = [...el.childNodes].some(n => n.nodeType === 3 && n.textContent.trim()) || el.querySelector(':scope > span, :scope > p, :scope > .mud-typography');
      if (!hasText || !(el.innerText || '').trim()) continue; // icon-only controls have nothing to cut off
      const cutX = hides.includes(s.overflowX) && el.scrollWidth > el.clientWidth + 2;
      const cutY = hides.includes(s.overflowY) && el.scrollHeight > el.clientHeight + 2;
      if (cutX || cutY) {
        const cls = [...el.classList].filter(c => !c.startsWith('b-')).slice(0, 3).map(c => `.${c}`).join('');
        clipped.push(`${el.tagName.toLowerCase()}${cls} "${(el.innerText || '').trim().replace(/\s+/g, ' ').slice(0, 40)}" (${cutX ? 'width' : 'height'})`);
      }
    }
    style.remove();
    return [...new Set(clipped)].slice(0, 10);
  });
}

// 2.4.7 Focus visible: Tab through the first controls and compare each one focused and unfocused.
async function focusVisible(page, steps = 30) {
  await page.evaluate(() => { document.activeElement?.blur(); window.scrollTo(0, 0); });
  await page.locator('body').click({ position: { x: 1, y: 1 } }).catch(() => { });
  const snapshot = () => page.evaluate(() => {
    const el = document.activeElement;
    if (!el || el === document.body) return null;
    const wrap = el.closest('.mud-input-control, .mud-switch, .mud-checkbox, .mud-radio, .mud-tab, .mud-nav-link, .mud-button-root, .mud-icon-button, .mud-chip, a') ?? el;
    const pick = e => { const s = getComputedStyle(e); const a = getComputedStyle(e, '::after'); const b = getComputedStyle(e, '::before');
      return [s.outlineStyle, s.outlineWidth, s.outlineColor, s.boxShadow, s.backgroundColor, s.borderColor, s.textDecorationLine, a.backgroundColor, a.opacity, b.backgroundColor, b.opacity].join('|'); };
    const parts = [el, wrap, ...wrap.querySelectorAll('.mud-input-outlined-border, .mud-button-icon-start, .mud-switch-thumb, .mud-icon-button')].map(pick).join('#');
    const tag = `${el.tagName.toLowerCase()}${el.getAttribute('aria-label') ? ` "${el.getAttribute('aria-label')}"` : (el.innerText || el.value || '').trim() ? ` "${(el.innerText || el.value).trim().replace(/\s+/g, ' ').slice(0, 30)}"` : ''}`;
    window.__a11yLast = el;
    return { tag, focused: parts };
  });
  const unfocused = () => page.evaluate(() => {
    const el = window.__a11yLast; el.blur();
    const wrap = el.closest('.mud-input-control, .mud-switch, .mud-checkbox, .mud-radio, .mud-tab, .mud-nav-link, .mud-button-root, .mud-icon-button, .mud-chip, a') ?? el;
    const pick = e => { const s = getComputedStyle(e); const a = getComputedStyle(e, '::after'); const b = getComputedStyle(e, '::before');
      return [s.outlineStyle, s.outlineWidth, s.outlineColor, s.boxShadow, s.backgroundColor, s.borderColor, s.textDecorationLine, a.backgroundColor, a.opacity, b.backgroundColor, b.opacity].join('|'); };
    const parts = [el, wrap, ...wrap.querySelectorAll('.mud-input-outlined-border, .mud-button-icon-start, .mud-switch-thumb, .mud-icon-button')].map(pick).join('#');
    el.focus({ focusVisible: true });
    return parts;
  });
  const missing = []; const seen = new Set(); let reached = 0;
  for (let i = 0; i < steps; i++) {
    await page.keyboard.press('Tab');
    await page.waitForTimeout(220); // let transitions finish
    const a = await snapshot();
    if (!a || seen.has(a.tag)) continue;
    seen.add(a.tag); reached++;
    const b = await unfocused();
    await page.waitForTimeout(220);
    if (a.focused === b) missing.push(a.tag);
  }
  return { reached, missing };
}

// ---- run ----
const browser = await playwright.chromium.launch();
const results = [];
for (const theme of themes) for (const vp of viewports) for (const view of views) {
  if (view.phoneOnly && !vp.phone) continue;
  const context = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, colorScheme: theme.toLowerCase(), reducedMotion: 'reduce' });
  await context.addInitScript(t => localStorage.setItem('theme', t), theme);
  const page = await context.newPage();
  const errors = []; page.on('pageerror', e => errors.push(e.message));
  const r = { view: view.id, theme, viewport: vp.id, fail: [], warn: [], info: [], incomplete: 0 };
  try {
    await page.goto(URL); await settle(page);
    await view.run(page, vp.phone);
    await page.addScriptTag({ content: axeSource });
    const axe = await page.evaluate(async () => await window.axe.run(document, {
      runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice', 'wcag2aaa'] },
      resultTypes: ['violations', 'incomplete'],
    }));
    for (const v of axe.violations) {
      const wcag = v.tags.some(t => /^wcag2(1|2)?a{1,2}$/.test(t)) && !v.tags.includes('wcag2aaa');
      const aaa = v.tags.includes('wcag2aaa');
      const sc = v.tags.filter(t => /^wcag\d{3,4}$/.test(t)).map(t => t.replace(/^wcag(\d)(\d)(\d+)$/, '$1.$2.$3')).join(', ');
      const entry = { rule: v.id, sc, impact: v.impact, help: v.help, nodes: v.nodes.slice(0, 8).map(n => `${n.target.join(' ')}${n.any[0]?.data?.contrastRatio ? ` (${n.any[0].data.contrastRatio}:1, needs ${n.any[0].data.expectedContrastRatio})` : ''}`), count: v.nodes.length };
      (aaa ? r.info : wcag ? r.fail : r.warn).push(entry);
    }
    r.incomplete = axe.incomplete.reduce((n, v) => n + v.nodes.length, 0);
    const custom = await page.evaluate(pageChecks, { phone: !!vp.phone });
    if (custom.reflow.length) r.fail.push({ rule: 'reflow', sc: '1.4.10', impact: 'serious', help: 'Content reflows at 320 px without horizontal scrolling', nodes: custom.reflow, count: custom.reflow.length });
    if (custom.nonText.length) r.fail.push({ rule: 'non-text-contrast', sc: '1.4.11', impact: 'serious', help: 'UI components and icons have 3:1 contrast with their background', nodes: custom.nonText.slice(0, 10), count: custom.nonText.length });
    if (custom.smallText.length) r.info.push({ rule: 'small-text', sc: '-', impact: 'minor', help: 'Text smaller than 12 px is hard to read', nodes: custom.smallText, count: custom.smallText.length });
    const clipped = await textSpacing(page);
    if (clipped.length) r.fail.push({ rule: 'text-spacing', sc: '1.4.12', impact: 'serious', help: 'No content is lost when text spacing is increased', nodes: clipped, count: clipped.length });
    if (!vp.phone && !view.id.startsWith('detail-') || view.id === 'detail-overview') {
      const f = await focusVisible(page);
      r.focusReached = f.reached;
      if (f.missing.length) r.fail.push({ rule: 'focus-visible', sc: '2.4.7', impact: 'serious', help: 'Keyboard focus is visible', nodes: f.missing, count: f.missing.length });
    }
  } catch (e) {
    r.fail.push({ rule: 'run-error', sc: '-', impact: 'critical', help: 'The view could not be checked', nodes: [String(e.message).split('\n')[0].slice(0, 200)], count: 1 });
  }
  if (errors.length) r.fail.push({ rule: 'page-error', sc: '-', impact: 'critical', help: 'Script error on the page', nodes: errors.slice(0, 3), count: errors.length });
  results.push(r);
  console.log(`${r.fail.length ? 'FAIL' : r.warn.length ? 'WARN' : 'PASS'} ${theme.padEnd(5)} ${vp.id.padEnd(9)} ${view.id.padEnd(19)} ${[...r.fail, ...r.warn].map(f => `${f.rule}(${f.count})`).join(' ')}`);
  await context.close();
}
await browser.close();

// ---- report ----
const failing = results.filter(r => r.fail.length).length;
const summary = { axe: axeVersion, when: new Date().toISOString(), views: results.length, failing, results };
if (args.json) fs.writeFileSync(path.resolve(args.json), JSON.stringify(summary, null, 1));
const byRule = kind => {
  const m = new Map();
  for (const r of results) for (const f of r[kind]) {
    const e = m.get(f.rule) ?? { ...f, where: [], nodes: new Set() };
    e.where.push(`${r.theme}/${r.viewport}/${r.view}`); f.nodes.forEach(n => e.nodes.size < 8 && e.nodes.add(n)); m.set(f.rule, e);
  }
  return [...m.values()];
};
const table = (rows) => rows.length ? ['| Rule | WCAG | Impact | Views | Examples |', '|---|---|---|---|---|',
  ...rows.map(e => `| \`${e.rule}\`: ${e.help} | ${e.sc || '-'} | ${e.impact ?? '-'} | ${e.where.length} | ${[...e.nodes].slice(0, 4).map(n => `\`${String(n).replace(/\|/g, '\\|').slice(0, 110)}\``).join('<br>')} |`)].join('\n') : 'None.';
const lines = [
  '# Accessibility results',
  '',
  `Generated by \`node tests/a11y/run-a11y.mjs\` on ${summary.when.slice(0, 10)} with axe-core ${axeVersion}. Standard: WCAG 2.2 level AA.`,
  `${results.length} view checks (${views.length} views × light/dark × 1280 px and 320 px): **${failing} failing**.`,
  '',
  '## Failures (WCAG 2.2 AA)', '', table(byRule('fail')), '',
  '## Warnings (axe best practice, not WCAG)', '', table(byRule('warn')), '',
  '## Information (AAA contrast, small text)', '', table(byRule('info')), '',
  '## Per view', '',
  '| Theme | Width | View | Result | Focus stops checked | Needs manual review (axe "incomplete") |', '|---|---|---|---|---|---|',
  ...results.map(r => `| ${r.theme} | ${r.viewport} | ${r.view} | ${r.fail.length ? 'FAIL' : r.warn.length ? 'warn' : 'pass'} | ${r.focusReached ?? '-'} | ${r.incomplete} |`),
  '',
  'Automated checks find roughly a third to a half of WCAG issues. Screen-reader use (NVDA or Narrator with the desktop app), zoom to 400 % and Windows high-contrast mode still need a manual pass.',
];
fs.writeFileSync(reportPath, lines.join('\n') + '\n');
console.log(`\n${failing} of ${results.length} view checks failing. Report: ${path.relative(process.cwd(), reportPath)}`);
stop(); // the server's pipes keep the event loop alive, so exit explicitly (the exit handler removes the work folder)
process.exit(failing ? 1 : 0);
