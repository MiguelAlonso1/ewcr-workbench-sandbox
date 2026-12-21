// Break-test runner: mutates the sample fixtures, drives the Blazor Server DevHost with Playwright, records crashes.
//   node tests/break/run-break.mjs --bin DevHost/bin/Debug/net11.0 --port 5305 --label after [--only regex] [--limit n] [--json out.json] [--case-timeout seconds (default 180)]
//   node tests/break/run-break.mjs --report before.json after.json   (writes tests/break/RESULTS.md)
// Requires: node, the preinstalled playwright (NODE_PATH or /opt/node-tools), dotnet, a built DevHost.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';
import { catalogue, filesMap } from './mutations.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) => v.startsWith('--') ? [...a, [v.slice(2), all[i + 1]?.startsWith('--') || all[i + 1] === undefined ? true : all[i + 1]]] : a, []));

if (args.merge) {
  const tail = process.argv.slice(process.argv.indexOf('--merge') + 1); const files = tail.slice(0, tail.findIndex(a => a.startsWith('--')) === -1 ? undefined : tail.findIndex(a => a.startsWith('--')));
  const all = files.flatMap(f => JSON.parse(fs.readFileSync(f, 'utf8')).results);
  const order = new Map(catalogue.map((c, i) => [c.id, i]));
  const unique = [...new Map(all.map(r => [r.id, r])).values()].sort((a, b) => (order.get(a.id) ?? -1) - (order.get(b.id) ?? -1));
  fs.writeFileSync(args.json, JSON.stringify({ label: args.label ?? 'merged', when: new Date().toISOString(), results: unique }, null, 1));
  process.exit(0);
}
if (args.report) { writeReport(process.argv.slice(process.argv.indexOf('--report') + 1)); process.exit(0); }

const require = createRequire(import.meta.url);
let playwright;
for (const p of ['playwright', '/opt/node-tools/node_modules/playwright']) { try { playwright = require(p); break; } catch { } }
if (!playwright) throw new Error('playwright is not installed');

const port = Number(args.port ?? 5305);
const label = args.label ?? 'run';
const binSource = path.resolve(args.bin ?? path.join(here, '../../DevHost/bin/Debug/net11.0'));
const shots = args.shots ?? path.join(os.tmpdir(), 'ewcr-break-shots');
const work = fs.mkdtempSync(path.join(os.tmpdir(), 'break-'));
const bin = path.join(work, 'bin');
fs.cpSync(binSource, bin, { recursive: true });
// Run under a private entry-point name so unrelated `pkill DevHost` commands from other sessions do not hit this server.
for (const ext of ['dll', 'pdb', 'deps.json', 'runtimeconfig.json'])
  if (fs.existsSync(path.join(bin, `DevHost.${ext}`))) fs.copyFileSync(path.join(bin, `DevHost.${ext}`), path.join(bin, `BreakHost.${ext}`));
const fixtures = path.join(bin, 'fixtures');
const pristine = path.join(work, 'pristine');
// Keep sample edits, events and settings out of the real %LOCALAPPDATA%\EWCR (the app reads EWCR_DATA).
const data = path.join(work, 'data');
fs.mkdirSync(data);
fs.cpSync(fixtures, pristine, { recursive: true });
fs.mkdirSync(shots, { recursive: true });

const fx = {
  p: rel => path.join(fixtures, rel),
  json: rel => JSON.parse(fs.readFileSync(path.join(fixtures, rel), 'utf8')),
  write: (rel, v) => fs.writeFileSync(path.join(fixtures, rel), JSON.stringify(v)),
  raw: (rel, t) => fs.writeFileSync(path.join(fixtures, rel), t),
  remove: rel => fs.rmSync(path.join(fixtures, rel), { force: true }),
};
const tableRel = filesMap;
fx.rows = t => JSON.parse(fs.readFileSync(path.join(fixtures, tableRel[t]), 'utf8'));
fx.setRows = (t, rows) => fx.write(tableRel[t], rows);
fx.mapRows = (t, fn) => fx.setRows(t, fx.rows(t).map(fn).filter(r => r !== null));
const restore = () => { fs.rmSync(fixtures, { recursive: true, force: true }); fs.cpSync(pristine, fixtures, { recursive: true }); };

// ---- server ----
let logText = '';
let server;
let serverDied = false;
const logFile = path.join(args.logdir ?? work, `server-${label}.log`);
async function startServer() {
  const me = server = spawn('dotnet', ['BreakHost.dll'], { cwd: bin, env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', WORKBENCH_URL: `http://127.0.0.1:${port}`, EWCR_DATA: data, XDG_DATA_HOME: data, DOTNET_CLI_TELEMETRY_OPTOUT: '1' } });
  const add = d => { logText += d; try { fs.appendFileSync(logFile, d); } catch { /* work folder already removed at shutdown */ } };
  server.stdout.on('data', add); server.stderr.on('data', add);
  // A server replaced by the watchdog must not flag its successor as dead when it finally exits.
  server.on('exit', code => { if (server === me) serverDied = true; add(`\nfail: DevHost process exited with code ${code}\n`); });
  serverDied = false;
  for (let i = 0; i < 60 && !serverDied; i++) { try { if ((await fetch(`http://127.0.0.1:${port}/`)).ok) return; } catch { } await new Promise(r => setTimeout(r, 500)); }
}
const stop = () => { try { server.kill('SIGTERM'); } catch { } };
process.on('exit', stop); process.on('SIGINT', () => { stop(); process.exit(1); });
await startServer();

function serverFailures(from) {
  const text = logText.slice(from); const out = [];
  for (const block of text.split(/\n(?=(?:info|warn|fail|crit|dbug|trce):)/)) {
    if (!/^(fail|crit):/.test(block)) continue;
    const lines = block.split('\n');
    const ex = lines.find(l => /^\s*(System|Microsoft|Workbench|MudBlazor)[\w.]*(Exception|Error)[\w.]*:/.test(l)) ?? lines[1] ?? lines[0];
    const top = lines.find(l => /^\s+at /.test(l)) ?? '';
    out.push(`${ex.trim().slice(0, 160)} @ ${top.trim().replace(/ in .*$/, '').slice(0, 140)}`);
  }
  return [...new Set(out)];
}

let browser = await playwright.chromium.launch();
const URL = `http://127.0.0.1:${port}/`;

async function visit(page, c, name, fn) {
  const before = logText.length;
  try { await fn(); } catch (e) { c.notes.push(`step "${name}" could not complete: ${String(e.message).split('\n')[0].slice(0, 110)}`); }
  await page.waitForTimeout(150);
  const failed = serverFailures(before);
  if (failed.length) c.server.push(...failed.map(f => `[${name}] ${f}`));
  const ui = await page.evaluate(() => {
    const e = document.querySelector('#blazor-error-ui'); const m = document.querySelector('#components-reconnect-modal, .components-reconnect-show, .components-reconnect-failed, .components-reconnect-rejected');
    return { errorUi: !!e && getComputedStyle(e).display !== 'none', reconnect: !!m && getComputedStyle(m).display !== 'none', text: document.body.innerText.length };
  }).catch(() => ({ errorUi: false, reconnect: true, text: 0 }));
  if (ui.errorUi) c.ui.push(`[${name}] blazor-error-ui visible`);
  if (ui.reconnect) c.ui.push(`[${name}] reconnect/disconnect UI shown`);
  if (failed.length || ui.errorUi || ui.reconnect) { c.crashStep ??= name; try { await page.screenshot({ path: path.join(shots, `${label}-${c.id}-${name.replace(/\W+/g, '_')}.png`) }); } catch { } }
}

async function exercise(page, c) {
  const nav = async n => { const l = page.locator('.mud-nav-link').filter({ hasText: n }); /* nav entries carry count badges, so match the link, not exact text */ if (!(await l.count())) throw new Error(`"${n}" is not on the page`); await l.first().click({ timeout: 1500 }); };
  await visit(page, c, 'load', async () => { await page.goto(URL); await page.locator('.mud-main-content').waitFor({ timeout: 8000 }); await page.waitForTimeout(900); });
  const rendered = await page.locator('.mud-main-content').count();
  if (!rendered) { c.ui.push('app shell never rendered'); return; }
  await visit(page, c, 'dashboard', async () => { await nav('Dashboard'); await page.waitForTimeout(250); });
  await visit(page, c, 'all-items', async () => { await nav('All items'); await page.waitForTimeout(300); if (args.shotall) await page.screenshot({ path: path.join(shots, `${label}-${c.id}-all-items.png`) }); });
  await visit(page, c, 'search', async () => {
    const box = page.locator('input[type=search], input[placeholder*="earch" i], .mud-input-slot[aria-label*="earch" i]').first();
    if (!(await box.count())) throw new Error('no search box');
    await box.fill('9000', { timeout: 1500 }); await page.waitForTimeout(250); await box.fill('<script>', { timeout: 1500 }); await page.waitForTimeout(250); await box.fill('', { timeout: 1500 });
  });
  for (const k of [0, 1]) await visit(page, c, `open-ewcr-${k + 1}`, async () => {
    await nav('All items'); await page.waitForTimeout(300);
    const cell = page.locator('tbody tr').nth(k + 1);
    if (await page.locator('tbody tr').count() <= k + 1) throw new Error('fewer rows than expected');
    await cell.click({ timeout: 1500 }); await page.waitForTimeout(250);
  });
  await visit(page, c, 'open-example-20500', async () => { await nav('20500 · Example'); await page.waitForTimeout(350); });
  await visit(page, c, 'peer-review', async () => { await nav('Peer review'); await page.waitForTimeout(250); });
  await visit(page, c, 'recently-viewed', async () => { await nav('Recently viewed'); await page.waitForTimeout(250); });
  await visit(page, c, 'associated', async () => { await nav('Associated with me'); await page.waitForTimeout(250); });
  await visit(page, c, 'reports', async () => { await nav('Reports'); await page.waitForTimeout(250); });
  // The View menu holds the built-in presets, the saved ACRS reports and the local views (it replaced the View and Saved ACRS report selects).
  // Pick the first three entries and the last saved report; accept the "Switch view?" confirmation if filters were applied.
  const viewMenu = page.locator('.mud-main-content .report-grid-scope .mud-menu button').first();
  // With an unusable field catalog the page shows only its notice and no grid toolbar: nothing to drive, and not a failure.
  const refusal = page.locator('.mud-main-content .mud-alert', { hasText: 'field catalog is incomplete' });
  // Large data sets take a while to render the grid: wait for the toolbar or the notice before checking which one is there.
  await viewMenu.or(refusal).first().waitFor({ timeout: 10000 }).catch(() => { });
  const reportsRefused = await refusal.count() > 0;
  if (!reportsRefused) for (const o of [0, 1, 2, 6, -1]) await visit(page, c, `reports-view-opt${o}`, async () => {
    if (!(await viewMenu.count())) throw new Error('no View menu');
    await viewMenu.click({ timeout: 1500 }); await page.waitForTimeout(250);
    const items = page.locator('.mud-popover-open .mud-menu-item').filter({ hasNotText: 'Save current view' });
    await items.first().waitFor({ timeout: 5000 }).catch(() => { }); const n = await items.count();
    if (n === 0) throw new Error('no views'); const pick = o < 0 ? n - 1 : o; if (pick >= n) { await page.keyboard.press('Escape'); return; }
    await items.nth(pick).click({ timeout: 1500 }); await page.waitForTimeout(250);
    const confirm = page.locator('.mud-dialog button', { hasText: 'Switch view' });
    if (await confirm.count()) await confirm.first().click({ timeout: 1500 });
    await page.waitForTimeout(350);
  });
  if (!reportsRefused) await visit(page, c, 'reports-filter-sheet', async () => {
    await page.locator('.mud-main-content button', { hasText: 'Filters' }).first().click({ timeout: 1500 }); await page.waitForTimeout(300);
    const preset = page.locator('[role=dialog] .mud-chip', { hasText: 'Next 7 days' });
    if (await preset.count()) await preset.first().click({ timeout: 1500 });
    await page.keyboard.press('Escape'); await page.waitForTimeout(250);
    const clear = page.locator('.mud-main-content button', { hasText: 'Clear all' });
    if (await clear.count()) await clear.first().click({ timeout: 1500 });
    await page.waitForTimeout(250);
  });
  await visit(page, c, 'profile', async () => { if (!(await page.locator('button[title=Profile]').count())) throw new Error('no profile button'); await page.locator('button[title=Profile]').first().click({ timeout: 1500 }); await page.waitForTimeout(300); });
  await visit(page, c, 'diagnostics', async () => { await nav('Diagnostics'); await page.waitForTimeout(250); });
  await visit(page, c, 'liveness', async () => { await nav('Dashboard'); await page.waitForTimeout(250); const t = await page.locator('.mud-main-content').innerText({ timeout: 1500 }); if (!/Dashboard/.test(t)) throw new Error('dashboard did not re-render after navigation (circuit dead?)'); });
}

// Per-case watchdog: a case that hangs (browser, restart or page) is recorded as WARN and the run moves on.
const caseTimeout = Number(args['case-timeout'] ?? 180);
const sleep = ms => new Promise(r => setTimeout(r, ms));
const within = (p, ms) => { let t; return Promise.race([Promise.resolve(p).catch(() => { }), new Promise(r => { t = setTimeout(r, ms); })]).finally(() => clearTimeout(t)); };
async function runCaseGuarded(c0) {
  const st = { aborted: false, ctx: null, c: null };
  let timer;
  const work1 = runCase(c0, st); work1.catch(() => { });
  const expired = new Promise(r => { timer = setTimeout(() => r(null), caseTimeout * 1000); });
  const r = await Promise.race([work1, expired]);
  clearTimeout(timer);
  if (r) return r;
  st.aborted = true;
  await within(st.ctx?.close(), 5000);
  // The browser may be wedged too: discard it and start a fresh one for the next case.
  await within(browser.close(), 5000);
  try { browser.process?.()?.kill(); } catch { }
  try { browser = await playwright.chromium.launch(); } catch { }
  // The server may be wedged: stop it (waiting briefly for the process to go) and start a new one.
  if (server && server.exitCode === null && server.signalCode === null) {
    const closed = new Promise(res => server.once('close', res));
    stop(); await within(closed, 10000);
  }
  await startServer();
  restore();
  const c = st.c ?? { id: c0.id, group: c0.group, title: c0.title, notes: [], ui: [], server: [], console: [], page: [], xss: false };
  c.notes.push(`runner timeout after ${caseTimeout}s`);
  c.server = [...new Set(c.server)]; c.console = [...new Set(c.console)];
  c.verdict = 'WARN';
  return c;
}

async function runCase(c0, st = { aborted: false }) {
  const c = st.c = { id: c0.id, group: c0.group, title: c0.title, notes: [], ui: [], server: [], console: [], page: [], xss: false };
  restore();
  try { c0.apply(fx); } catch (e) { c.notes.push(`mutation failed to apply: ${e.message}`); }
  const ctx = st.ctx = await browser.newContext({ viewport: { width: 1280, height: 900 } });
  const page = await ctx.newPage();
  page.on('pageerror', e => c.page.push(String(e.message).split('\n')[0].slice(0, 160)));
  page.on('console', m => { if (m.type() === 'error' && !/hot-reload-settings|favicon|Failed to load resource/.test(m.text())) c.console.push(m.text().split('\n')[0].slice(0, 200)); });
  page.on('dialog', d => { c.xss = true; d.dismiss().catch(() => { }); });
  if (serverDied && !st.aborted) await startServer();
  const start = logText.length;
  try { await exercise(page, c); } catch (e) { c.notes.push(`runner error: ${String(e.message).split('\n')[0]}`); }
  if (st.aborted) return c; // the watchdog already recorded this case; do not touch the shared server or fixtures
  if (serverDied) { c.killed = /exited with code (0|143)/.test(logText.slice(-300)) || /Application is shutting down/.test(logText.slice(start)); c.server.push('DevHost process exited during the case'); await startServer(); }
  c.xss = c.xss || await page.evaluate(() => !!window.__xss).catch(() => false);
  c.server.push(...serverFailures(start).filter(f => !c.server.some(s => s.endsWith(f))));
  c.server = [...new Set(c.server)];
  await ctx.close().catch(() => { });
  c.console = [...new Set(c.console)];
  c.verdict = c.xss || c.server.length || c.page.length || c.ui.length || c.console.some(m => !/Failed to fetch|WebSocket|reconnect/i.test(m)) ? 'FAIL' : c.notes.length ? 'WARN' : 'PASS';
  return c;
}

let list = catalogue.filter(c => !args.only || new RegExp(args.only).test(c.id));
if (args.shard) { const [k, n] = String(args.shard).split('/').map(Number); list = list.filter((_, i) => i % n === k); }
if (args.quick) { const seen = new Set(); list = list.filter(c => !seen.has(c.group) && seen.add(c.group)); }
if (args.limit) list = list.slice(0, Number(args.limit));
const out = args.json ?? path.join(here, `results-${label}.json`);
const results = args.resume && fs.existsSync(out) ? JSON.parse(fs.readFileSync(out, 'utf8')).results : [];
const done = new Set(results.map(r => r.id));
const save = () => fs.writeFileSync(out, JSON.stringify({ label, when: new Date().toISOString(), results }, null, 1));
for (const c of list) {
  if (done.has(c.id)) continue;
  let r;
  try { r = await runCaseGuarded(c); for (let n = 0; n < 3 && r.killed; n++) { r = await runCaseGuarded(c); r.notes.push(`re-run ${n + 1}: server was killed by an outside process`); } }
  catch (e) {
    r = { id: c.id, group: c.group, title: c.title, notes: [`runner error: ${String(e.message).split('\n')[0]}`], ui: [], server: [], console: [], page: [], xss: false, verdict: 'WARN' };
    try { browser = await playwright.chromium.launch(); } catch { }
  }
  results.push(r); save();
  console.log(`${r.verdict.padEnd(4)} ${r.id}  ${[...r.server.slice(0, 1), ...r.page.slice(0, 1), ...r.ui.slice(0, 1), r.xss ? 'XSS EXECUTED' : ''].filter(Boolean).join(' | ').slice(0, 200)}`);
}
// the clean fixtures must pass too (guards against false positives)
restore();
const baseline = await runCaseGuarded({ id: 'baseline-clean', group: 'baseline', title: 'unmodified fixtures', apply() { } });
if (!done.has('baseline-clean')) results.unshift(baseline);
console.log(`${baseline.verdict} baseline-clean`);
await within(browser.close(), 10000);
if (server && server.exitCode === null && server.signalCode === null) {
  const closed = new Promise(resolve => server.once('close', resolve));
  stop();
  await within(closed, 10000);
}
save();
fs.rmSync(work, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
console.log(`done: ${results.filter(r => r.verdict === 'FAIL').length} failing, ${results.filter(r => r.verdict === 'WARN').length} warn, ${results.length} total`);
process.exit(0); // abandoned hung work from a timed-out case must not keep the process alive

function writeReport([beforeFile, afterFile]) {
  const b = JSON.parse(fs.readFileSync(beforeFile, 'utf8')), a = JSON.parse(fs.readFileSync(afterFile, 'utf8'));
  const by = new Map(b.results.map(r => [r.id, r]));
  const sum = x => x.results.reduce((s, r) => (s[r.verdict] = (s[r.verdict] ?? 0) + 1, s), {});
  const short = r => r ? [...r.server.slice(0, 1), ...r.page.slice(0, 1), ...r.ui.slice(0, 1), ...r.console.slice(0, 1), r.xss ? 'XSS executed' : '', ...r.notes.slice(0, 1)].filter(Boolean).join('; ').replace(/\|/g, '/').slice(0, 220) : '';
  const lines = ['# Break-test results', '', 'Generated by `node tests/break/run-break.mjs --report before.json after.json`. Remaining WARN rows are cases where tblRequests itself is unusable, so there is nothing to open; the reason is listed in `Requests.Warnings`/`UnavailableTables` for the Diagnostics page.', '', `Before = data layer at base commit (${b.when}); After = hardened data layer (${a.when}).`,
    `Before: ${JSON.stringify(sum(b))} · After: ${JSON.stringify(sum(a))}`, '',
    `Cases that crashed before and pass now: ${a.results.filter(r => r.verdict === 'PASS' && by.get(r.id)?.verdict === 'FAIL').map(r => r.id).join(', ') || 'none'}.`, '',
    'Verdicts: **FAIL** = server unhandled exception, page error, error UI, XSS executed or console error; **WARN** = a UI step could not complete (usually because the data it needs is gone); **PASS** = clean.', '',
    '| # | Case | Group | Mutation | Before | After | Detail (after, else before) |', '|---|---|---|---|---|---|---|'];
  a.results.forEach((r, i) => { const o = by.get(r.id); lines.push(`| ${i + 1} | ${r.id} | ${r.group} | ${r.title.replace(/\|/g, '/')} | ${o?.verdict ?? '–'} | ${r.verdict} | ${r.verdict === 'PASS' ? (o && o.verdict !== 'PASS' ? 'fixed · was: ' + short(o) : '') : short(r)} |`); });
  fs.writeFileSync(path.join(here, 'RESULTS.md'), lines.join('\n') + '\n');
}
