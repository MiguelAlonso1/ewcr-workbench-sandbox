// Mutation catalogue as code. Each case: { id, group, title, apply(fx) }.
// fx: { json(rel) -> parsed, write(rel, value), raw(rel, text), remove(rel), rows(table), setRows(table, rows), mapRows(table, fn) }
const FILES = {
  tblRequests: 'json/acrs/tblRequests.json', tblRequestAssignments: 'json/acrs/tblRequestAssignments.json',
  tblRequestDateTime: 'json/acrs/tblRequestDateTime.json', tblRequestMilestones: 'json/acrs/tblRequestMilestones.json',
  tblHistory: 'json/acrs/tblHistory.json', tblObstacles: 'json/acrs/tblObstacles.json', tblUsers: 'json/acrs/tblUsers.json',
  tblUserMRV: 'json/acrs/tblUserMRV.json', tblStatus: 'json/acrs/tblStatus.json', tblReportFields: 'json/acrs/tblReportFields.json',
  tblReportDefs: 'json/acrs/tblReportDefs.json', tblReleases: 'json/acrs/tblReleases.json',
  tblUserNew: 'json/ernie/tblUserNew.json', statusPages: 'json/status-pages/data.json',
  expectedCommits: 'git/expected-commits.json', scenarios: 'scenarios/reconciliation-scenarios.json', manifest: 'json/manifest.json',
};
export const XSS = [
  '<img src=x onerror="window.__xss=(window.__xss||0)+1">',
  '<script>window.__xss=1</script>',
  '"><svg onload="window.__xss=1">',
  "';window.__xss=1;//",
  '<a href="javascript:window.__xss=1">click</a>',
].join(' ');
export const SQLI = "Robert'); DROP TABLE tblRequests;-- ' OR 1=1 -- \" ; EXEC xp_cmdshell('x')";
export const UNICODE = 'مرحبا بالعالم \u202Eevil\u202C 😀👨‍👩‍👧‍👦 \u200B\u200B\u200Dzero\u2060width ‮RTL‬ ﷽ Ṩ̷̢͓͕̰͍͚ ' + '\ud83d\ude00';
export const LONG = 'A'.repeat(20000);
export const LONGWORD = ('wordwithoutspaces' + 'x'.repeat(60) + ' ').repeat(400);
const lone = '\\ud800';

const cases = [];
const add = (id, group, title, apply) => cases.push({ id, group, title, apply });

// ---- File level: missing / empty / invalid / wrong root ----
for (const [name, rel] of Object.entries(FILES)) {
  add(`file-missing-${name}`, 'file', `${name}: file missing`, fx => fx.remove(rel));
  add(`file-invalid-${name}`, 'file', `${name}: truncated / invalid JSON`, fx => fx.raw(rel, '[ { "a": 1, '));
}
for (const name of ['tblRequests', 'tblRequestAssignments', 'tblUsers', 'tblReportFields', 'tblReportDefs', 'tblUserNew', 'manifest', 'statusPages']) {
  const rel = FILES[name];
  add(`file-empty-${name}`, 'file', `${name}: zero-byte file`, fx => fx.raw(rel, ''));
}
for (const name of ['tblRequests', 'tblUsers', 'tblUserNew', 'tblReportFields', 'tblRequestDateTime']) {
  const rel = FILES[name];
  add(`file-objroot-${name}`, 'file', `${name}: root is an object, not an array`, fx => fx.raw(rel, '{"rows":[]}'));
  add(`file-nullroot-${name}`, 'file', `${name}: root is null`, fx => fx.raw(rel, 'null'));
}
add('file-binary-tblRequests', 'file', 'tblRequests: binary garbage', fx => fx.raw(FILES.tblRequests, '\u0000\u0001\u0002\ufffd\ufffd'));
add('file-deep-tblRequests', 'file', 'tblRequests: 200-level nested JSON', fx => fx.raw(FILES.tblRequests, '['.repeat(200) + ']'.repeat(200)));
add('file-rowsnotobjects-tblRequests', 'file', 'tblRequests: rows are numbers/strings/null/arrays', fx => fx.setRows('tblRequests', [1, 'x', null, [1], true, {}]));
add('file-lonesurrogate-tblRequests', 'file', 'tblRequests: lone UTF-16 surrogate escape in simpleDesc', fx => {
  const t = JSON.stringify(fx.rows('tblRequests')); fx.raw(FILES.tblRequests, t.replace('"simpleDesc":"', `"simpleDesc":"${lone}`));
});
add('file-allgone', 'file', 'every acrs table removed', fx => { for (const n of Object.keys(FILES).filter(k => k.startsWith('tbl') && k !== 'tblUserNew')) fx.remove(FILES[n]); });
add('file-allempty-arrays', 'file', 'every acrs table = []', fx => { for (const n of Object.keys(FILES).filter(k => k.startsWith('tbl') && k !== 'tblUserNew')) fx.write(FILES[n], []); });

// ---- Field level on tblRequests ----
const reqText = ['simpleDesc', 'detailDesc'];
const hostile = { xss: XSS, sqli: SQLI, unicode: UNICODE, long20k: LONG, longword: LONGWORD };
for (const [k, v] of Object.entries(hostile))
  add(`req-text-${k}`, 'text', `tblRequests simpleDesc/detailDesc/system/status/programmer = ${k}`, fx => fx.mapRows('tblRequests', (r, i) => i % 3 === 0 ? { ...r, simpleDesc: v, detailDesc: v, system: v, programmer: v, assignedTo: v, requestedBy: v, lead: v, environment: v, priority: v } : r));
add('req-status-hostile', 'text', 'tblRequests status = xss / null / number (peer review match off)', fx => fx.mapRows('tblRequests', (r, i) => i % 4 === 0 ? { ...r, status: XSS } : i % 4 === 1 ? { ...r, status: null } : i % 4 === 2 ? { ...r, status: 5 } : r));
for (const f of ['simpleDesc', 'status', 'system', 'programmer', 'reqState', 'environment', 'detailDesc'])
  add(`req-null-${f}`, 'null', `tblRequests.${f} = null in all rows`, fx => fx.mapRows('tblRequests', r => ({ ...r, [f]: null })));
for (const f of ['simpleDesc', 'status', 'system', 'programmer', 'targetDate'])
  add(`req-number-${f}`, 'type', `tblRequests.${f} = 42 (number for string/date)`, fx => fx.mapRows('tblRequests', r => ({ ...r, [f]: 42 })));
add('req-bool-strings', 'type', 'tblRequests bool columns = "yes"/"no" strings, ints as strings, reals as strings', fx => fx.mapRows('tblRequests', r => {
  const o = { ...r }; for (const [k, v] of Object.entries(o)) { if (typeof v === 'boolean') o[k] = v ? 'yes' : 'no'; else if (typeof v === 'number') o[k] = String(v) + 'x'; } o.intSysId = r.intSysId; o.reqId = r.reqId; return o; }));
add('req-numbers-extreme', 'type', 'tblRequests numeric columns = -1 / 2^31 / 1e308', fx => fx.mapRows('tblRequests', (r, i) => {
  const o = { ...r }; const v = [-1, 2147483648, 1e308][i % 3]; for (const [k, x] of Object.entries(o)) if (typeof x === 'number' && k !== 'intSysId' && k !== 'reqId') o[k] = v; return o; }));
add('req-numeric-as-object', 'type', 'tblRequests non-key columns = {} / []', fx => fx.mapRows('tblRequests', (r, i) => { const o = { ...r }; for (const k of Object.keys(o)) if (k !== 'intSysId' && k !== 'reqId' && i % 2) o[k] = i % 4 === 1 ? {} : []; return o; }));
add('req-key-intSysId-null', 'keys', 'tblRequests.intSysId = null (every 5th row)', fx => fx.mapRows('tblRequests', (r, i) => i % 5 === 0 ? { ...r, intSysId: null } : r));
add('req-key-intSysId-string', 'keys', 'tblRequests.intSysId = numeric string "700001"', fx => fx.mapRows('tblRequests', r => ({ ...r, intSysId: String(r.intSysId) })));
add('req-key-intSysId-float', 'keys', 'tblRequests.intSysId = 700001.5 / 1e20', fx => fx.mapRows('tblRequests', (r, i) => i % 2 ? { ...r, intSysId: 700001.5 } : { ...r, intSysId: 1e20 }));
add('req-key-intSysId-dup', 'keys', 'tblRequests duplicate intSysId (all rows share one)', fx => fx.mapRows('tblRequests', r => ({ ...r, intSysId: 700001 })));
add('req-key-reqId-dup', 'keys', 'tblRequests duplicate reqId (pairs)', fx => fx.mapRows('tblRequests', (r, i) => ({ ...r, reqId: 90001 + Math.floor(i / 2) })));
add('req-key-reqId-bad', 'keys', 'tblRequests.reqId = 0 / -5 / null / "abc" / 12345678901', fx => fx.mapRows('tblRequests', (r, i) => i % 6 === 0 ? { ...r, reqId: [0, -5, null, 'abc', 12345678901, 7][(i / 6) % 6 | 0] } : r));
add('req-key-reqId-missing', 'keys', 'tblRequests.reqId property removed', fx => fx.mapRows('tblRequests', r => { const { reqId, ...rest } = r; return rest; }));
for (const [k, v] of Object.entries({ 'min': '0001-01-01T00:00:00', 'max': '9999-12-31T23:59:59', 'junk': 'not a date', 'us': '12/25/2026 3pm', 'tz-plus': '2026-12-18T08:00:00+14:00', 'tz-minus': '2026-12-18T08:00:00-12:00', 'epoch': '1970-01-01T00:00:00Z', 'space': '   ', 'leap': '2026-02-30T00:00:00', 'yearfirst': '99999-01-01' }))
  add(`req-date-${k}`, 'date', `tblRequests targetDate/dateImplemented/enteredDateGMT = ${JSON.stringify(v)}`, fx => fx.mapRows('tblRequests', (r, i) => i % 2 ? { ...r, targetDate: v, dateImplemented: v, enteredDateGMT: v, desiredDate: v } : r));
add('req-dates-null', 'date', 'tblRequests all date columns null', fx => fx.mapRows('tblRequests', r => { const o = { ...r }; for (const k of Object.keys(o)) if (/date|GMT/i.test(k)) o[k] = null; return o; }));
add('req-dates-numbers', 'date', 'tblRequests all date columns epoch numbers', fx => fx.mapRows('tblRequests', r => { const o = { ...r }; for (const k of Object.keys(o)) if (/date|GMT/i.test(k)) o[k] = 1766000000000; return o; }));
add('req-extra-props', 'type', 'tblRequests: 500 extra columns / duplicate property names in JSON text', fx => {
  const text = JSON.stringify(fx.rows('tblRequests')).replace(/"simpleDesc":/g, '"simpleDesc":"first","simpleDesc":'); fx.raw(FILES.tblRequests, text); });
add('req-huge-row-count', 'size', 'tblRequests x40 rows (6,400) with unique ids', fx => fx.setRows('tblRequests', Array.from({ length: 40 }, (_, c) => fx.rows('tblRequests').map(r => ({ ...r, intSysId: r.intSysId + c * 100000, reqId: r.reqId + c * 1000 }))).flat()));

// ---- Child tables ----
add('assign-orphan', 'keys', 'tblRequestAssignments: all intSysId unknown (orphans)', fx => fx.mapRows('tblRequestAssignments', r => ({ ...r, intSysId: r.intSysId + 5000000 })));
add('assign-null-fields', 'null', 'tblRequestAssignments usrName/role/dueDate/currentRole = null', fx => fx.mapRows('tblRequestAssignments', r => ({ ...r, usrName: null, role: null, dueDate: null, currentRole: null })));
add('assign-types', 'type', 'tblRequestAssignments currentRole = "yes", usrName = 7, role = {}', fx => fx.mapRows('tblRequestAssignments', r => ({ ...r, currentRole: 'yes', usrName: 7, role: {}, dueDate: 'soon' })));
add('assign-hostile', 'text', 'tblRequestAssignments usrName/role = xss + long', fx => fx.mapRows('tblRequestAssignments', (r, i) => i % 3 ? r : { ...r, usrName: XSS + LONG, role: UNICODE }));
add('assign-key-bad', 'keys', 'tblRequestAssignments.intSysId null / "x" / missing', fx => fx.mapRows('tblRequestAssignments', (r, i) => i % 3 === 0 ? { ...r, intSysId: null } : i % 3 === 1 ? { ...r, intSysId: 'x' } : (({ intSysId, ...rest }) => rest)(r)));
add('assign-dups', 'keys', 'tblRequestAssignments every row duplicated x3', fx => fx.setRows('tblRequestAssignments', fx.rows('tblRequestAssignments').flatMap(r => [r, r, r])));
add('assign-me-ambiguous', 'keys', 'tblRequestAssignments: everything assigned to current user', fx => fx.mapRows('tblRequestAssignments', r => ({ ...r, usrName: 'Test Developer', currentRole: true })));
add('dt-dup', 'keys', 'tblRequestDateTime duplicate intSysId', fx => fx.setRows('tblRequestDateTime', fx.rows('tblRequestDateTime').flatMap(r => [r, r])));
add('dt-types', 'type', 'tblRequestDateTime hours = "abc" / null / -9999 / 1e308 / true', fx => fx.mapRows('tblRequestDateTime', (r, i) => ({ ...r, actPgmrTime: ['abc', null, -9999, 1e308, true][i % 5], estPgmrTime: ['1', {}, [], 'x', -1][i % 5] })));
add('dt-dates', 'date', 'tblRequestDateTime dates = 0001 / 9999 / junk', fx => fx.mapRows('tblRequestDateTime', (r, i) => { const o = { ...r }; for (const k of Object.keys(o)) if (/date/i.test(k)) o[k] = ['0001-01-01T00:00:00', '9999-12-31T00:00:00', 'junk'][i % 3]; return o; }));
add('ms-nulls', 'null', 'tblRequestMilestones status/environment/enteredDateGMT = null', fx => fx.mapRows('tblRequestMilestones', r => ({ ...r, status: null, environment: null, enteredDateGMT: null })));
add('ms-dates', 'date', 'tblRequestMilestones enteredDateGMT = 0001 / 9999 / junk', fx => fx.mapRows('tblRequestMilestones', (r, i) => ({ ...r, enteredDateGMT: ['0001-01-01T00:00:00', '9999-12-31T23:59:59', 'junk'][i % 3] })));
add('ms-review-nodate', 'date', 'peer-review milestones lose their date', fx => fx.mapRows('tblRequestMilestones', r => /Peer Review/.test(r.status) ? { ...r, enteredDateGMT: null } : r));
add('ms-hostile', 'text', 'tblRequestMilestones status/environment hostile text', fx => fx.mapRows('tblRequestMilestones', r => ({ ...r, status: XSS, environment: LONG })));
add('hist-hostile', 'text', 'tblHistory note/enteredBy/noteType = xss, SQLi, unicode, 20k', fx => fx.mapRows('tblHistory', (r, i) => ({ ...r, note: [XSS, SQLI, UNICODE, LONG, LONGWORD][i % 5], enteredBy: [XSS, SQLI, UNICODE, LONG, null][i % 5], noteType: [XSS, null, 5, {}, 'ok'][i % 5] })));
add('hist-dates', 'date', 'tblHistory dateEnteredGMT = 0001 / 9999 / junk / null', fx => fx.mapRows('tblHistory', (r, i) => ({ ...r, dateEnteredGMT: ['0001-01-01T00:00:00', '9999-12-31T23:59:59', 'junk', null][i % 4] })));
add('hist-orphan', 'keys', 'tblHistory orphan intSysId', fx => fx.mapRows('tblHistory', r => ({ ...r, intSysId: -1 })));
add('obst-hostile', 'text', 'tblObstacles status/obstacleDesc hostile or null', fx => fx.mapRows('tblObstacles', (r, i) => ({ ...r, status: i % 2 ? XSS : null, obstacleDesc: i % 2 ? LONG : UNICODE })));

// ---- Users / MRV / Ernie ----
add('users-dup-usrId', 'keys', 'tblUsers duplicate usrId (all = 1)', fx => fx.mapRows('tblUsers', r => ({ ...r, usrId: 1 })));
add('users-dup-login', 'keys', 'tblUsers: every user has current user login & name (ambiguous)', fx => fx.mapRows('tblUsers', r => ({ ...r, loginName: 'AETH\\N900001', usrName: 'Test Developer' })));
add('users-null', 'null', 'tblUsers loginName/usrName/usrEMail/usrId = null', fx => fx.mapRows('tblUsers', r => ({ ...r, loginName: null, usrName: null, usrEMail: null, usrId: null })));
add('users-types', 'type', 'tblUsers usrId="1", active="yes", admin=1, lastLoginGMT=junk', fx => fx.mapRows('tblUsers', r => ({ ...r, usrId: String(r.usrId), active: 'yes', admin: 1, lastLoginGMT: 'junk' })));
add('users-hostile', 'text', 'tblUsers usrName/mgrName/usrEMail hostile', fx => fx.mapRows('tblUsers', r => ({ ...r, usrName: r.usrId === 1 ? r.usrName : XSS, mgrName: UNICODE, usrEMail: LONG, defaultSystem: SQLI })));
add('users-current-missing', 'keys', 'tblUsers: current user row removed', fx => fx.mapRows('tblUsers', r => r.usrId === 1 ? null : r));
add('mrv-null-date', 'null', 'tblUserMRV lastViewedGMT null', fx => fx.mapRows('tblUserMRV', r => ({ ...r, lastViewedGMT: null })));
add('mrv-junk', 'date', 'tblUserMRV dates 0001 / 9999 / junk / number', fx => fx.mapRows('tblUserMRV', (r, i) => ({ ...r, lastViewedGMT: ['0001-01-01T00:00:00Z', '9999-12-31T23:59:59Z', 'junk', 5][i % 4] })));
add('mrv-orphan', 'keys', 'tblUserMRV orphan intSysId + string usrId', fx => fx.mapRows('tblUserMRV', (r, i) => i % 2 ? { ...r, intSysId: 1 } : { ...r, usrId: String(r.usrId) }));
add('mrv-dups', 'keys', 'tblUserMRV every row x4 (same request viewed repeatedly)', fx => fx.setRows('tblUserMRV', fx.rows('tblUserMRV').flatMap(r => [r, r, r, r])));
add('ernie-null', 'null', 'tblUserNew all fields null', fx => fx.mapRows('tblUserNew', r => Object.fromEntries(Object.keys(r).map(k => [k, null]))));
add('ernie-hostile', 'text', 'tblUserNew Email/Phone/Notes/AetnaID hostile', fx => fx.mapRows('tblUserNew', r => ({ ...r, Email: XSS, Phone: LONG, Notes: UNICODE + SQLI, AetnaID: 5, UserFirstName: XSS })));
add('ernie-dup', 'keys', 'tblUserNew duplicate UserName rows', fx => fx.setRows('tblUserNew', fx.rows('tblUserNew').flatMap(r => [r, { ...r, UserType: 'dup' }])));
add('ernie-types', 'type', 'tblUserNew booleans = "yes", UserName = 900001', fx => fx.mapRows('tblUserNew', r => ({ ...r, DisabledUser: 'yes', DeveloperRights: 'maybe', UserName: r.UserName === 'N900001' ? 'N900001' : 900001 })));
add('manifest-no-user', 'keys', 'manifest.currentUser missing', fx => { const m = fx.json(FILES.manifest); delete m.currentUser; fx.write(FILES.manifest, m); });
add('manifest-bad-anchor', 'date', 'manifest anchors = junk', fx => { const m = fx.json(FILES.manifest); m.anchorUtc = 'soon'; m.anchorLocalTime = 12; fx.write(FILES.manifest, m); });
add('manifest-anchor-min', 'date', 'manifest anchors = 0001-01-01 / 9999-12-31', fx => { const m = fx.json(FILES.manifest); m.anchorUtc = '0001-01-01T00:00:00Z'; m.anchorLocalTime = '9999-12-31T23:59:59'; fx.write(FILES.manifest, m); });
add('manifest-user-unknown', 'keys', 'manifest.currentUser = login/name not in tblUsers', fx => { const m = fx.json(FILES.manifest); m.currentUser = { login: 'X\\nobody', usrName: 'Nobody' }; fx.write(FILES.manifest, m); });
add('manifest-user-hostile', 'text', 'manifest.currentUser login/name = xss', fx => { const m = fx.json(FILES.manifest); m.currentUser = { login: XSS, usrName: XSS }; fx.write(FILES.manifest, m); });
add('manifest-user-types', 'type', 'manifest.currentUser fields = numbers / null', fx => { const m = fx.json(FILES.manifest); m.currentUser = { login: 5, usrName: null }; fx.write(FILES.manifest, m); });

// ---- Report catalog / definitions ----
add('rf-sql-notallowed', 'report', 'tblReportFields.sqlFldName not allow-listed expressions', fx => fx.mapRows('tblReportFields', (r, i) => ({ ...r, sqlFldName: ['r.[x]; DROP TABLE tblRequests', '(SELECT 1)', 'r.[reqId] --', "x.[a]", null, 5, '', 'r.[a b]', 'dt.[1abc]'][i % 9] })));
add('rf-types', 'report', 'tblReportFields.fldType = "Z" / null / "" / 5 / "II"', fx => fx.mapRows('tblReportFields', (r, i) => ({ ...r, fldType: ['Z', null, '', 5, 'II', 'b'][i % 6] })));
add('rf-null-name', 'report', 'tblReportFields.fldName/displayFldName null or xss', fx => fx.mapRows('tblReportFields', (r, i) => i % 2 ? { ...r, fldName: null } : { ...r, displayFldName: XSS + LONG }));
add('rf-dup', 'report', 'tblReportFields duplicate fldName (conflicting types)', fx => fx.setRows('tblReportFields', fx.rows('tblReportFields').flatMap(r => [r, { ...r, fldType: 'B', displayFldName: 'dup' }])));
add('rf-type-mismatch', 'report', 'tblReportFields types swapped vs data (REQID=B, STATUS=I, TGTDATE=R)', fx => fx.mapRows('tblReportFields', r => ({ ...r, fldType: { REQID: 'B', STATUS: 'I', TGTDATE: 'R', SYSTEM: 'D', PRIORITY: 'B' }[r.fldName] ?? r.fldType })));
add('rf-default-empty', 'report', 'tblReportFields has no default fields / REQID removed', fx => fx.mapRows('tblReportFields', r => r.fldName === 'REQID' || r.fldName === 'SIMPLEDESC' ? null : { ...r, default: false }));
const defs = {
  empty: '', null: null, number: 12, garbage: 'garbage', nopipes: 'FSREQID0', short: 'FS|REQID', 'no-width': 'FS|REQID|0', 'width-abc': 'FS|REQID|0|abc',
  'width-neg': 'FS|REQID|0|-50:FS|STATUS|1|-1', 'width-huge': 'FS|REQID|0|999999999999:FS|STATUS|1|2147483648', 'pos-huge': 'FS|REQID|99999999999|70:FS|STATUS|-5|70',
  unknown: 'XX|FOO|1|2:ZZ', colons: ':::::::', 'bad-order': 'OB|REQID|Sideways|0:OB|NOPE|Descending|x', 'unknown-field': 'FS|NOSUCHFIELD|0|70:FS|ALSO_MISSING|1|70',
  dupfield: 'FS|REQID|0|70:FS|REQID|1|70:FS|REQID|2|70', pipes: '|'.repeat(5000), long20k: 'FS|REQID|0|70:'.repeat(1500), xss: 'FS|' + XSS + '|0|70', unicode: 'FS|' + UNICODE + '|0|70',
  filters: 'FL|REQID|=|abc:FL|STATUS|contains|:FL|TGTDATE|>=|junk', 'type-unknown': 'FS|REQID|0|70:GR|NOPE',
};
for (const [k, v] of Object.entries(defs))
  add(`rd-def-${k}`, 'report', `tblReportDefs.rptDef = ${k}`, fx => fx.mapRows('tblReportDefs', r => ({ ...r, rptDef: v })));
add('rd-types', 'report', 'tblReportDefs rptId/views/usrId wrong types', fx => fx.mapRows('tblReportDefs', (r, i) => ({ ...r, views: ['x', null, -5, 1e20][i % 4], usrId: ['1', null, 9999, 'x'][i % 4], rptType: ['Q', null, 5, 'M'][i % 4], rptDesc: [XSS, null, LONG, UNICODE][i % 4] })));
add('rd-dup-id', 'report', 'tblReportDefs duplicate rptId', fx => fx.mapRows('tblReportDefs', r => ({ ...r, rptId: 9001 })));
add('rd-id-bad', 'report', 'tblReportDefs rptId null / string / missing', fx => fx.mapRows('tblReportDefs', (r, i) => i % 3 === 0 ? { ...r, rptId: null } : i % 3 === 1 ? { ...r, rptId: 'abc' } : (({ rptId, ...rest }) => rest)(r)));
add('rd-owner-orphan', 'report', 'tblReportDefs owned by unknown users, org hostile', fx => fx.mapRows('tblReportDefs', r => ({ ...r, usrId: 424242, org: XSS })));
add('rd-lastrun', 'date', 'tblReportDefs lastRunGMT = 0001 / junk / number', fx => fx.mapRows('tblReportDefs', (r, i) => ({ ...r, lastRunGMT: ['0001-01-01T00:00:00Z', 'junk', 7][i % 3] })));
add('rel-dup', 'keys', 'tblReleases duplicate releaseDesc', fx => fx.setRows('tblReleases', fx.rows('tblReleases').flatMap(r => [r, r])));
add('rel-null', 'null', 'tblReleases releaseDesc null / dates junk', fx => fx.mapRows('tblReleases', (r, i) => i % 2 ? { ...r, releaseDesc: null } : { ...r, releaseDate: '9999-12-31', codeFreezeDate: 'x' }));
add('rel-hostile', 'text', 'tblReleases releaseDesc xss / 20k', fx => fx.mapRows('tblReleases', (r, i) => ({ ...r, releaseDesc: i % 2 ? XSS : LONG })));
add('status-junk', 'type', 'tblStatus rows = numbers / nulls / hostile text', fx => fx.setRows('tblStatus', [1, null, 'x', { status: XSS }, {}]));

// ---- Evidence sources ----
add('tracker-types', 'evidence', 'status-pages: items not an array / refs null / links not objects', fx => { const d = fx.json(FILES.statusPages); d.items = d.items.map((it, i) => i % 3 === 0 ? { ...it, refs: null } : i % 3 === 1 ? { ...it, links: [1, 'x', null], refs: [5, null, {}] } : { ...it, title: 5, status: [] }); fx.write(FILES.statusPages, d); });
add('tracker-items-object', 'evidence', 'status-pages: items is an object', fx => fx.write(FILES.statusPages, { items: { a: 1 } }));
add('tracker-hostile', 'evidence', 'status-pages: titles/notes/links = xss, javascript: urls, 20k', fx => { const d = fx.json(FILES.statusPages); d.items = d.items.map(it => ({ ...it, title: XSS, notes: LONG, waitingOn: UNICODE, links: [{ label: XSS, href: 'javascript:window.__xss=1' }, { label: 'x', href: 'data:text/html,<script>window.__xss=1</script>' }] })); fx.write(FILES.statusPages, d); });
add('tracker-root-array', 'evidence', 'status-pages root is an array', fx => fx.write(FILES.statusPages, []));
add('commits-weird', 'evidence', 'expected-commits subjects with EWCR separators, newlines, " · ", xss, 20k', fx => { const d = fx.json(FILES.expectedCommits); d.commits = (d.commits || []).map((c, i) => ({ ...c, subject: ['EWCR:90001 · fake · Merge commit', 'EWCR #90001\nEWCR-90002\tEWCR90003', XSS, LONG, 'ＥＷＣＲ ９００００１', UNICODE, null][i % 7], authorDate: [null, 'junk', 5][i % 3], ewcrs: [['90001'], [90001, null, 'x'], null][i % 3], branches: [null, [1, {}], 'x'][i % 3] })); fx.write(FILES.expectedCommits, d); });
add('commits-nocommits', 'evidence', 'expected-commits.commits missing / not array', fx => fx.write(FILES.expectedCommits, { commits: 'none' }));
add('scen-nulls', 'evidence', 'reconciliation scenarios: observations null, rules missing, workflow numbers', fx => { const d = fx.json(FILES.scenarios); d.scenarios = (d.scenarios || []).map((s, i) => i % 2 ? { ...s, observations: null, workflow: 5 } : { ...s, ewcr: null, expectedFindings: 'x' }); delete d.rules; fx.write(FILES.scenarios, d); });
add('scen-hostile', 'evidence', 'reconciliation scenarios: hostile text in observations/rules', fx => { const d = fx.json(FILES.scenarios); d.rules = Object.fromEntries(Object.keys(d.rules || {}).map(k => [k, { message: XSS + LONG }])); fx.write(FILES.scenarios, d); });

export const catalogue = cases;
export const filesMap = FILES;
