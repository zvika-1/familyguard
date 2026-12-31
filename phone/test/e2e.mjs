// האפליקציה בדפדפן אמיתי מול סביבת הדמה, עם חוקי האבטחה האמיתיים. מחשב מדומה כותב וקורא דרך REST.
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import assert from 'node:assert/strict';
const { chromium } = createRequire(import.meta.url)('playwright');
const shots = process.argv[2], types = { js: 'text/javascript', css: 'text/css', html: 'text/html', png: 'image/png', webmanifest: 'application/json' };
const server = createServer(async (q, r) => { const f = q.url.split('?')[0].slice(1) || 'index.html'; try { r.writeHead(200, { 'content-type': types[f.split('.').pop()] }).end(await readFile(new URL('../dist/' + f, import.meta.url))); } catch { r.writeHead(404).end(); } });
await new Promise((ok) => server.listen(0, '127.0.0.1', ok));
const url = `http://127.0.0.1:${server.address().port}/?emu`, id = Date.now().toString(36);
const browser = await chromium.launch(), errors = [];
async function phone(name) {
  const p = await (await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, locale: 'he-IL' })).newPage();
  p.setDefaultTimeout(8000); p.on('pageerror', (e) => errors.push(e.message)); p.on('console', (m) => m.type() === 'error' && errors.push(m.text())); p.on('dialog', (d) => d.accept());
  await p.goto(url); await p.getByText('כניסה עם Google').waitFor(); await p.evaluate((n) => window.testLogin(n), name + id); return p;
}
const post = async (u, b) => (await fetch(u, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(b) })).json();
const db = async (path, token, method = 'GET', body) => { const r = await fetch(`http://127.0.0.1:9000/${path}.json?ns=demo-fg-default-rtdb&auth=${token}`, { method, body: body === undefined ? undefined : JSON.stringify(body) }); assert.ok(r.ok, `${method} ${path} ${r.status}`); return r.json(); };
const until = async (f, what) => { for (let i = 0; i < 40; i++) { const v = await f(); if (v) return v; await new Promise((r) => setTimeout(r, 150)); } assert.fail(what); };
const shot = (p, n, fullPage = true) => shots && p.screenshot({ path: `${shots}/phone-${n}.png`, fullPage });
try {
  const mom = await phone('mom');
  await mom.getByLabel('שם המשפחה').fill('משפחת כהן'); await mom.getByText('יצירת משפחה').click();
  await mom.getByText('עוד לא חובר מחשב').waitFor();
  // ילד חדש: שגיאה ברורה ואז שמירה
  await mom.getByText('הוספת ילד או אורח').click(); await mom.getByLabel('שם', { exact: true }).fill('דן <b>'); await mom.getByText('שמירה').click();
  await mom.getByText('צריך לקבוע סיסמה').waitFor();
  await mom.getByLabel(/סיסמה, לפחות/).fill('1234'); await mom.locator('#hr0').fill('15:00-20:00'); assert.equal(await mom.locator('#hr1').isVisible(), false); await mom.locator('#quota').selectOption('3'); await mom.getByText('שמירה').click(); await mom.getByText('כמה דקות ביום').waitFor();
  await mom.locator('#mn0').fill('90'); await mom.locator('#week').fill('600'); await mom.locator('#ok6').uncheck();
  await mom.locator('#by').selectOption('each'); assert.equal(await mom.locator('#mn3').inputValue(), '90'); await mom.locator('#by').selectOption('group');
  await mom.locator('#end').selectOption('Limit'); await mom.locator('#endapps').selectOption('Only'); await mom.getByText('שמירה').click(); await mom.getByText('לפחות תוכנה אחת').waitFor();
  const add = async (list, exe) => { await mom.locator(`#l-${list}`).getByText('בחירת תוכנות').click(); await mom.locator('#other').fill(exe); await mom.getByRole('button', { name: 'הוספה', exact: true }).click(); await mom.getByRole('button', { name: 'סיום' }).click(); };
  await add('end', 'WinWord');
  await add('apps', 'Game'); await mom.locator('#sbon').check(); await mom.locator('#sb').fill('45'); await mom.locator('#hwcount').uncheck(); await mom.locator('#hwnet').check();
  assert.ok(await mom.getByRole('button', { name: 'שמירה' }).evaluate((b) => { scrollTo(0, 0); const r = b.getBoundingClientRect(); return r.top >= 0 && r.bottom <= innerHeight; }), 'כפתור השמירה תמיד על המסך'); assert.ok(await mom.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'רוחב העריכה'); await shot(mom, 'editor'); await mom.getByText('שמירה').click();
  await mom.getByRole('heading', { name: 'דן <b>' }).waitFor();                // טקסט של ילד לא הופך ל-HTML
  // מחשב מצטרף עם הקוד
  await mom.getByText('הוספת מחשב').click(); const code = (await mom.locator('.code').textContent()).replace('-', ''); await shot(mom, 'settings');
  const pc = await post('http://127.0.0.1:9099/identitytoolkit.googleapis.com/v1/accounts:signUp?key=x', { returnSecureToken: true }), t = pc.idToken;
  const { fid } = await db('joinCodes/' + code, t); await db(`families/${fid}/devices/${pc.localId}`, t, 'PUT', { name: 'המחשב בסלון', code }); const L = `families/${fid}/live`;
  const [uid, node] = Object.entries(await db(L + '/users', t))[0], dan = JSON.parse(node);
  assert.deepEqual(dan.Policy.Hours, { 0: [{ Start: 900, End: 1200 }], 1: [{ Start: 900, End: 1200 }], 2: [{ Start: 900, End: 1200 }], 3: [{ Start: 900, End: 1200 }], 4: [{ Start: 900, End: 1200 }], 6: [] });
  assert.equal(dan.Policy.DailyMinutes[4], 90); assert.equal(dan.Policy.WeeklyMinutes, 600); assert.deepEqual([dan.Policy.TimeUp, dan.Policy.TimeUpApps, dan.Policy.TimeUpList], ['Limit', 'Only', ['winword.exe']]); assert.deepEqual(dan.Policy.Apps, [{ Exe: 'game.exe', DailyMinutes: null }]); assert.deepEqual([dan.Policy.ShabbatBefore, dan.Policy.ShabbatAfter, dan.Policy.HomeworkCounts, dan.Policy.HomeworkNoInternet], [45, null, false, true]); assert.match(dan.Hash, /^210000\./);
  const d = new Date(), hist = JSON.stringify({ Minutes: 42, Apps: { 'game.exe': 30, 'chrome.exe': 12 }, Images: 6, Sites: { 'ynet.co.il': 3 }, Blocked: { 'poki.com': 'משחקים' } }), day = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`, use = JSON.stringify({ Minutes: 42, Apps: { 'game.exe': 30, 'chrome.exe': 12 } });
  await db(`families/${fid}`, t, 'PATCH', { [`live/status/${pc.localId}`]: JSON.stringify({ At: d, User: dan.Policy.DisplayName }), [`live/apps/${pc.localId}`]: JSON.stringify({ 'calculatorapp.exe': 'מחשבון', 'game.exe': 'משחק <b>', 'winword.exe': 'וורד (Word)' }), [`live/usage/${day}/${uid}/${pc.localId}`]: use, [`history/${day}/${uid}/${pc.localId}`]: hist, [`audit/${day}/${pc.localId}/1-0`]: JSON.stringify({ At: d, User: 'דן', Text: 'נכנס' }),
    'live/requests/r1': JSON.stringify({ Id: 'r1', UserId: uid, UserName: 'דן', Kind: 'Time', Value: '', Reason: '<img src=x onerror=alert(1)>', At: d }) });
  await mom.getByText('המשפחה', { exact: true }).click(); await mom.getByText('עכשיו: המחשב בסלון').waitFor(); await mom.getByText(/היום 42 דק׳/).waitFor(); await mom.getByText(/השבוע 42 דק׳ מתוך 10 שע׳/).waitFor(); await mom.getByText('<img src=x').waitFor(); await shot(mom, 'home');
  await mom.locator('.hot').getByText('30 דקות').click();
  await until(async () => !(await db(L + '/requests', t)) && JSON.parse(Object.values(await db(L + '/grants', t) || {})[0] || '{}').UserId === uid, 'approve');
  await mom.locator('.card').filter({ hasText: 'לכל המשפחה' }).getByText('נעילה עכשיו').click(); await until(async () => (await db(L + '/overrides', t))?.lock?.['*'], 'lock');
  await mom.getByText(/נעול עד/).click(); await until(async () => !(await db(L + '/overrides', t)), 'unlock');
  // בחירה לפי שם מתוך מה שמותקן במחשב
  await mom.locator('.card').filter({ hasText: 'דן <b>' }).getByText('הגדרות').click(); await mom.locator('#l-apps').getByText('משחק <b>').waitFor(); await mom.locator('#l-hw').getByText('בחירת תוכנות').click();
  await mom.locator('#find').fill('מחש'); assert.equal(await mom.locator('#all label').count(), 1); await mom.locator('#all input').check(); await shot(mom, 'picker', false); await mom.getByRole('button', { name: 'סיום' }).click(); await mom.locator('#l-hw').getByText('מחשבון ✕').waitFor(); await shot(mom, 'editor2', false);
  // אתרים: ברירת המחדל של ילד חדש, רשימה, ושגיאה ברורה
  const P = async () => JSON.parse(Object.values(await db(L + '/users', t))[0]).Policy; assert.deepEqual((await P()).BlockedTopics, ['adult', 'gambling', 'drugs', 'dating', 'piracy']); assert.equal((await P()).Sites, 'Filter'); assert.equal((await P()).Images, 'Modest'); await mom.locator('#images').selectOption('Strict');
  await mom.evaluate(() => { document.querySelectorAll('[data-topic]').forEach((x) => { x.checked = false; }); }); await mom.locator('#sites').selectOption('Only'); assert.equal(await mom.locator('#topics').isVisible(), false); await mom.locator('#sites').selectOption('Filter'); for (const k of ['adult', 'gambling', 'drugs', 'dating', 'piracy']) await mom.locator(`[data-topic=${k}]`).check();
  await mom.locator('[data-topic=games]').check(); await mom.locator('#no').fill('bla'); await mom.getByRole('button', { name: 'שמירה' }).click(); await mom.getByText('"bla" לא נראה').waitFor(); await mom.locator('#no').fill('https://www.bad.com/x');
  await mom.locator('#sites').scrollIntoViewIfNeeded(); await shot(mom, 'sites', false); await mom.getByRole('button', { name: 'שמירה' }).click(); await until(async () => { const p = await P(); return p.Images === 'Strict' && p.BlockedSites[0] === 'bad.com' && p.BlockedTopics.includes('games'); }, 'sites');
  const ask = (Id, Link) => db(`${L}/requests/${Id}`, t, 'PUT', JSON.stringify({ Id, UserId: uid, UserName: 'דן', Kind: 'Site', Value: 'roblox.com', Link, Reason: '', At: d }));
  await ask('r2', 'javascript:alert(1)'); await mom.getByRole('heading', { name: /אתר roblox.com/ }).waitFor(); assert.equal(await mom.locator('.hot a').count(), 0); await ask('r2', 'https://roblox.com/games/5'); await mom.locator('.hot a').waitFor(); await shot(mom, 'site-request', false);
  await mom.getByText('לתמיד', { exact: true }).click(); await until(async () => (await P()).AllowedSites[0] === 'roblox.com' && !(await db(L + '/requests', t)), 'forever'); assert.match(JSON.parse(Object.values(await db(L + '/users', t))[0]).Hash, /^210000/);
  // רשת עם נטפרי
  await db(`${L}/status/${pc.localId}`, t, 'PUT', JSON.stringify({ At: d, User: '', Network: { Id: 'n1', Name: 'הבית', Detected: 'rimon' }, SiteProblem: 'יציאה 53 תפוסה', ImageProblem: 'אין מודל' })); await mom.getByText('יציאה 53 תפוסה').waitFor(); await mom.getByText('הסתרת התמונות לא פועלת').waitFor();
  await mom.locator('nav').getByText('הגדרות').click(); await mom.getByText('זוהה רימון').waitFor({ state: 'attached' }); await mom.locator('[data-net="0"]').selectOption('netfree'); await mom.locator('[data-too="0"]').check(); await mom.locator('[data-net="0"]').scrollIntoViewIfNeeded(); await shot(mom, 'networks', false); await mom.getByText('שמירת הרשתות').click();
  await until(async () => JSON.parse(await db(L + '/settings', t) || '{}').Networks?.[0]?.Provider === 'netfree', 'network'); assert.ok(await mom.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'רוחב הגדרות'); await mom.locator('nav').getByText('המשפחה').click();
  await mom.locator('.card').filter({ hasText: 'דן <b>' }).getByText('הגדרות').click();
  await mom.getByRole('button', { name: 'שמירה' }).click(); await until(async () => JSON.parse(Object.values(await db(L + '/users', t))[0]).Policy.HomeworkApps[0] === 'calculatorapp.exe', 'homework apps');
  // כפתור העדכון מוביל ישר לקובץ
  await mom.locator('nav').getByText('הגדרות').click(); const apk = 'https://github.com/zvika-1/familyguard/releases/download/v9.0.0/FamilyGuard.apk'; let info = { version: '9.0.0' };
  await mom.route('**/version.json*', (r) => r.fulfill({ json: info, headers: { 'access-control-allow-origin': '*' } }));
  await mom.getByText('(APK)').click(); await mom.getByText('עוד לא פורסם').waitFor(); info.apk = apk; let asked = ''; await mom.route(apk, (r) => { asked = r.request().url(); r.fulfill({ status: 204 }); });
  await mom.getByText('(APK)').click(); await until(() => asked === apk, 'apk'); await mom.unroute('**/version.json*');
  await mom.locator('nav').getByText('דוחות').click(); await mom.getByText('סה״כ 42 דק׳').waitFor(); await mom.getByText('נכנס').waitFor(); await mom.getByText('ynet.co.il').waitFor(); await mom.getByText('תמונות שהוסתרו: 6').waitFor(); await shot(mom, 'reports');
  const back = (n) => { const x = new Date(d.getFullYear(), d.getMonth(), d.getDate() - n); return `${x.getFullYear()}-${String(x.getMonth() + 1).padStart(2, '0')}-${String(x.getDate()).padStart(2, '0')}`; };
  await db(`families/${fid}/history`, t, 'PATCH', Object.fromEntries(Array.from({ length: 58 }, (_, i) => [`${back(i + 1)}/${uid}/${pc.localId}`, JSON.stringify({ Minutes: 30 + i * 37 % 90, Apps: { 'game.exe': 20 } })]))); await mom.getByRole('button', { name: 'רענון' }).click(); await mom.getByText('מ-7 הימים שלפני').waitFor(); await shot(mom, 'reports-week');
  for (const [n, bars] of [['4 שבועות', 4], ['8 שבועות', 8], ['היום', 0], ['7 ימים', 7]]) { await mom.getByRole('button', { name: n }).click(); await until(async () => await mom.locator('.bars').first().locator('i').count().catch(() => 0) === bars || (!bars && !(await mom.locator('.bars').count()) && await mom.getByText('מהממוצע').count()), n); if (bars === 8) await shot(mom, 'reports-long'); assert.ok(await mom.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'רוחב ' + n); }
  // משימה: הגדרה, דיווח מהמחשב, אישור; משימה חד-פעמית נמחקת; ביטול פרס
  await mom.locator('nav').getByText('המשפחה').click(); const edit = () => mom.locator('.card').filter({ has: mom.getByRole('heading', { name: 'דן <b>' }) }).getByRole('button', { name: 'הגדרות' }).click(); await edit();
  await mom.getByText('הוספת משימה').click(); await mom.getByLabel('שם המשימה').fill('כלים <b>'); await mom.getByLabel('דקות', { exact: true }).fill('0'); await mom.getByRole('button', { name: 'שמירה' }).click(); await mom.getByText('צריך לכתוב כמה דקות').waitFor(); await mom.getByLabel('דקות', { exact: true }).fill('20'); await mom.getByText('פעם אחת בלבד').click(); await mom.locator('#tasks').scrollIntoViewIfNeeded(); await shot(mom, 'tasks', false); await mom.getByRole('button', { name: 'שמירה' }).click();
  const chore = await until(async () => (await P()).Tasks[0], 'task'); assert.deepEqual([chore.Name, chore.Minutes, chore.Once], ['כלים <b>', 20, true]);
  await db(`${L}/requests/k1`, t, 'PUT', JSON.stringify({ Id: 'k1', UserId: uid, UserName: 'דן', Kind: 'Time', Value: '', Task: chore.Id, Reason: 'כלים <b>', Minutes: 20, At: d })); await mom.getByText('סיים/ה משימה: כלים <b>').waitFor(); await shot(mom, 'task', false); await mom.getByText('אישור הפרס, 20 דקות').click();
  await until(async () => { const w = Object.values(await db(L + '/rewards', t) || {}); return w.length === 1 && JSON.parse(w[0]).UserId === uid && !(await P()).Tasks.length && !(await db(L + '/requests', t)); }, 'reward'); await mom.getByText('פרסים שעוד לא נוצלו: 20 דק׳').waitFor(); await edit(); await mom.getByText('ביטול הפרס').click(); await until(async () => !(await db(L + '/rewards', t)), 'unreward'); await mom.getByText('ביטול', { exact: true }).click();
  // הודעות כשהאפליקציה סגורה: הצד של המסך, מול תחליף לקוד של אנדרואיד
  const nat = await (await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, locale: 'he-IL' })).newPage(); nat.setDefaultTimeout(8000); await nat.addInitScript(() => { const L = window.inboxCalls = []; let on = false; const f = (n, v) => async (x) => { L.push([n, x]); if (v !== undefined) on = v; return { on }; }; window.fakeInbox = { status: f('status'), enable: f('enable', true), update: f('update'), disable: f('disable', false), test: f('test') }; });
  await db(`${L}/requests/k2`, t, 'PUT', JSON.stringify({ Id: 'k2', UserId: uid, UserName: 'דן', Kind: 'Time', Minutes: 30, At: 'x1' }));
  await nat.goto(url); await nat.getByText('כניסה עם Google').waitFor(); await nat.evaluate((n) => window.testLogin(n), 'mom' + id); await nat.getByText('לקבל הודעות גם').waitFor(); await shot(nat, 'inbox', false); await nat.getByRole('button', { name: 'כן', exact: true }).click(); await until(async () => !(await nat.getByText('לקבל הודעות גם').count()), 'inbox on');
  const calls = () => nat.evaluate(() => window.inboxCalls), en = (await calls()).find((x) => x[0] === 'enable')[1]; assert.equal(en.fid, fid); assert.ok(en.token.length > 20 && en.db && en.key); assert.deepEqual(en.known.filter((x) => x[0] === 'r'), ['r|k2|x1']);
  if (process.env.INBOX) console.log('INBOX ' + JSON.stringify({ ...en }));
  await db(`${L}/requests/k2`, t, 'DELETE'); await until(async () => (await calls()).some((x) => x[0] === 'update'), 'update'); await nat.locator('nav').getByText('הגדרות').click(); await nat.locator('#inbox').getByText('הודעת ניסיון').click(); await until(async () => (await calls()).some((x) => x[0] === 'test'), 'test'); await nat.locator('#inbox').scrollIntoViewIfNeeded(); await shot(nat, 'inbox-on', false);
  await nat.getByText('יציאה מהחשבון').click(); await nat.getByText('כניסה עם Google').waitFor(); assert.ok((await calls()).some((x) => x[0] === 'disable')); await nat.close();
  // התראה חיה, "ראיתי" נשמר בטלפון הזה, ומחשב שנעלם
  await db(`${L}/alerts/${pc.localId}`, t, 'PUT', JSON.stringify([{ At: new Date(Date.now() - 60000), User: 'דן', Text: 'תוכנה חדשה: <b>Steam</b>', Alert: true }])); await db(`${L}/status/${pc.localId}`, t, 'PUT', JSON.stringify({ At: new Date(Date.now() - 4 * 864e5), User: '' }));
  await mom.locator('nav').getByText('המשפחה').click(); await mom.locator('#alerts').getByText('תוכנה חדשה: <b>Steam</b>').waitFor(); await mom.locator('#alerts').getByText('המחשב לא התחבר').waitFor(); await shot(mom, 'alerts', false); await mom.getByText('ראיתי').click(); await until(async () => !(await mom.locator('#alerts').count()), 'seen');
  await mom.reload(); await mom.getByRole('heading', { name: 'דן <b>' }).waitFor(); assert.equal(await mom.locator('#alerts').count(), 0); await mom.locator('nav').getByText('דוחות').click(); await mom.getByText('התראות מהשבוע האחרון').waitFor(); await mom.getByText('לאשר לתמיד').click(); await until(async () => (await P()).AllowedSites.includes('poki.com'), 'poki');
  // הורה שני מצטרף, ואז מוסר
  await mom.locator('nav').getByText('הגדרות').click(); await mom.getByText('הוספת הורה').click(); const pcode = await mom.locator('.code').textContent();
  const dad = await phone('dad'); await dad.getByLabel('קוד').fill('AAAA-AAAA'); await dad.getByRole('button', { name: 'הצטרפות' }).click(); await dad.getByText('הקוד לא נכון').waitFor();
  await dad.getByLabel('קוד').fill(pcode); await dad.getByRole('button', { name: 'הצטרפות' }).click(); await dad.getByRole('heading', { name: 'דן <b>' }).waitFor();
  for (const th of ['night', 'kids', 'space', 'classic', 'nature', 'contrast']) { await dad.evaluate((x) => { document.documentElement.dataset.theme = x; }, th); if (th === 'night') await shot(dad, 'night'); assert.ok(await dad.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'רוחב ' + th); }
  await mom.locator('.card').filter({ hasText: 'הורים' }).getByText('הסרה').click(); await dad.getByText('משפחה חדשה').waitFor();
  const bad = errors.filter((e) => !/permission_denied|permission denied|version\.json|ERR_TUNNEL|CORS|Failed to load resource/i.test(e)); assert.deepEqual(bad, []);
  console.log('phone e2e ok');
} finally { await browser.close(); server.close(); }
