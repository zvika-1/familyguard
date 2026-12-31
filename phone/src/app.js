import { initializeApp } from 'firebase/app';
import { getAuth, onAuthStateChanged, GoogleAuthProvider, signInWithPopup, signInWithRedirect, signInWithCredential, signOut, connectAuthEmulator } from 'firebase/auth';
import { getDatabase, ref, onValue, get, set, update, query, orderByKey, startAt, connectDatabaseEmulator } from 'firebase/database';
import { Capacitor, registerPlugin } from '@capacitor/core';
import { SocialLogin } from '@capgo/capacitor-social-login';
import * as M from './model.js';

const native = Capacitor.isNativePlatform();      // בתוך קובץ ה-APK
const SITE = 'https://zvika-1.github.io/familyguard/', DOWNLOADS = 'https://github.com/zvika-1/familyguard/releases/download/';

const local = ['127.0.0.1', 'localhost'].includes(location.hostname), emu = local && new URLSearchParams(location.search).has('emu');
const cfg = emu ? { apiKey: 'x', projectId: 'demo-fg', authDomain: 'localhost', databaseURL: 'http://127.0.0.1:9000/?ns=demo-fg-default-rtdb' } : CONFIG;
// הודעות כשהאפליקציה סגורה: קיים רק באפליקציה לאנדרואיד (Inbox.java). בסביבת הדמה אפשר להחליף אותו
const inbox = emu && window.fakeInbox || (native ? registerPlugin('Inbox') : null);
let inboxOn = null;                               // null = עוד לא ידוע או לא קיים
const $app = document.getElementById('app');
const THEMES = { clean: 'נקי', night: 'לילה', nature: 'טבע', kids: 'ילדים', space: 'חלל', classic: 'קלאסי', contrast: 'ניגודיות גבוהה' };

// ---------- תבניות: כל ערך עובר ניקוי, כי ילדים כותבים חלק מהטקסטים ----------
class Html { constructor(s) { this.s = s; } }
const esc = (v) => v instanceof Html ? v.s : Array.isArray(v) ? v.map(esc).join('') : v === null || v === undefined || v === false ? '' : String(v).replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
const h = (s, ...v) => new Html(s.reduce((a, x, i) => a + x + (i < v.length ? esc(v[i]) : ''), ''));
const btn = (act, text, cls = '', data = {}) => h`<button type="button" class="${cls}" data-act="${act}" ${Object.entries(data).map(([k, v]) => h`data-${k}="${v}" `)}>${text}</button>`;
const time = (t) => new Date(t).toLocaleTimeString('he-IL', { hour: '2-digit', minute: '2-digit' });

let toastTimer;
function toast(text) { const t = document.getElementById('toast'); t.textContent = text; t.className = 'show'; clearTimeout(toastTimer); toastTimer = setTimeout(() => { t.className = ''; }, 3500); }
function theme(id) { document.documentElement.dataset.theme = id; localStorage.fgTheme = id; document.querySelector('meta[name=theme-color]').content = getComputedStyle(document.documentElement).getPropertyValue('--bg').trim(); }
theme(THEMES[localStorage.fgTheme] ? localStorage.fgTheme : 'clean');

// ---------- מצב ----------
let auth, db, user = null, fid = null, raw = null, S = null, view = { name: 'home' }, history = null, audit = null, online = true, stop = [];
const path = (p = '') => `families/${fid}${p && '/' + p}`;
const live = (values) => update(ref(db, path('live')), values);     // כל הפריטים יחד, או כלום
const J = JSON.stringify;

function start() {
  if (!cfg.apiKey) { show(h`<section class="card"><h1>Family Guard</h1><p>האפליקציה עוד לא חוברה ל-Firebase.</p></section>`); return; }
  const app = initializeApp(cfg); auth = getAuth(app); db = getDatabase(app);
  if (emu) {
    connectAuthEmulator(auth, 'http://127.0.0.1:9099', { disableWarnings: true }); connectDatabaseEmulator(db, '127.0.0.1', 9000);
    window.testLogin = (n) => signInWithCredential(auth, GoogleAuthProvider.credential(J({ sub: n, email: `${n}@example.com`, email_verified: true })));
  }
  onAuthStateChanged(auth, async (u) => {
    if (!u && inbox) { inboxOn = false; inbox.disable().catch(console.error); }
    stop.forEach((f) => f()); stop = []; user = u; fid = raw = S = history = audit = null; view = { name: 'home' };
    if (!u) return render();
    stop.push(onValue(ref(db, `userFamilies/${u.uid}`), (s) => {
      const id = Object.keys(s.val() || {})[0] || null;
      if (id === fid && id) return;
      fid = id; if (fid) listen(); else render();
    }, fail));
    stop.push(onValue(ref(db, '.info/connected'), (s) => { online = s.val(); document.querySelector('#offline')?.toggleAttribute('hidden', online); }));
  });
}
function listen() {
  const parts = {}, need = ['name', 'live', 'devices', 'parents'];
  // רק מה שהמסך צריך; ההיסטוריה והיומן נטענים כשפותחים דוח
  for (const k of need) stop.push(onValue(ref(db, path(k)), (s) => {
    parts[k] = s.val(); if (Object.keys(parts).length < need.length) return;
    raw = { ...parts }; S = M.read(raw); tellInbox();
    if (view.name === 'home' || (view.name === 'settings' && !document.activeElement?.closest('input,select')) || !$app.dataset.ready) render();
    const n = S.requests.length; document.title = n ? `(${n}) Family Guard` : 'Family Guard';
  }, async (e) => { if (/permission/i.test(e.message)) { await set(ref(db, `userFamilies/${user.uid}/${fid}`), null); toast('אין לך יותר גישה למשפחה הזאת'); } else fail(e); }));
}
setInterval(() => { if (raw && view.name === 'home') { S = M.read(raw); render(); } }, 30000);   // "מחובר", זמנים שפגו

/** מה שכבר על המסך לא יגיע גם כהודעה. */
let told = '';
async function tellInbox() {
  if (!inbox) return;
  try {
    if (inboxOn === null) { inboxOn = (await inbox.status()).on; if (view.name !== 'user') render(); }
    const known = M.known(raw.live), key = known.join(); if (!inboxOn || told === fid + key) return;
    told = fid + key; await inbox.update({ ...inboxLogin(), known });
  } catch (e) { console.error(e); }
}
const inboxLogin = () => ({ db: cfg.databaseURL, key: cfg.apiKey, token: user.refreshToken, fid });
const inboxCard = () => inbox && inboxOn !== null && h`<section class="card" id="inbox"><h2>הודעות כשהאפליקציה סגורה</h2><p class="muted">בקשות, משימות והתראות. הטלפון בודק בערך כל רבע שעה, ולפעמים אנדרואיד דוחה את הבדיקה כדי לחסוך בסוללה.</p>
  ${inboxOn ? h`<p class="on">פועל</p><div class="row">${btn('inboxtest', 'הודעת ניסיון')}${btn('inboxoff', 'כיבוי')}</div>` : btn('inboxon', 'הפעלה', 'main')}</section>`;

function fail(e) {
  console.error(e);
  toast(/permission/i.test(e.code + e.message) ? 'אין הרשאה לפעולה הזאת' : /network|offline/i.test(e.code + e.message) ? 'אין חיבור לאינטרנט' : e.message || 'משהו השתבש');
}
function show(html, nav = false) {
  $app.dataset.ready = '1';
  $app.innerHTML = html.s;
  document.querySelector('nav')?.remove();
  if (nav) document.body.insertAdjacentHTML('beforeend', h`<nav>${[['home', 'המשפחה'], ['reports', 'דוחות'], ['settings', 'הגדרות']].map(([n, t]) => h`<button type="button" data-act="go" data-to="${n}" ${view.name === n ? new Html('aria-current="page"') : ''}>${t}</button>`)}</nav>`.s);
}
function go(name, more = {}) { view = { name, ...more }; render(); scrollTo(0, 0); }

// ---------- מסכים ----------
function render() {
  if (!user) return show(h`<section class="card center"><h1>Family Guard להורים</h1><p>אישור בקשות, זמנים וחסימות לכל המחשבים של המשפחה.</p>${btn('login', 'כניסה עם Google', 'main')}<p class="muted">הכניסה להורים בלבד. ילדים נכנסים רק במחשב.</p></section>`);
  if (!fid) return show(h`<h1>שלום</h1>
    <section class="card"><h2>משפחה חדשה</h2><label>שם המשפחה<input id="fname" maxlength="60" autocomplete="off"></label>${btn('create', 'יצירת משפחה', 'main')}</section>
    <section class="card"><h2>הצטרפות להורה השני</h2><p class="muted">בטלפון של ההורה השני: הגדרות, ואז "הוספת הורה".</p><label>קוד<input id="pcode" dir="ltr" autocapitalize="characters" autocomplete="off"></label>${btn('join', 'הצטרפות')}</section>
    ${btn('logout', 'יציאה מהחשבון')}`);
  if (!S) return show(h`<p class="center">טוען...</p>`);
  ({ home, user: editor, reports, settings })[view.name]();
}

function controls(id, who) {
  const one = (k, off, on, cls) => S[k][id] ? btn('override', `${on} עד ${time(S[k][id])} · ביטול`, 'main', { k, id, m: 0 }) : btn('override', off, cls, { k, id });
  return h`<div class="row">${one('pause', 'השהיית חסימות', 'מושהה', '')}${one('nonet', 'ניתוק אינטרנט', 'מנותק', '')}${one('lock', 'נעילה עכשיו', 'נעול', 'danger')}
    <select aria-label="לכמה זמן, ${who}" data-dur="${id}">${[[30, 'לחצי שעה'], [60, 'לשעה'], [120, 'לשעתיים'], [1440, 'ל-24 שעות']].map(([v, t]) => h`<option value="${v}" ${(durations[id] || 60) == v ? new Html('selected') : ''}>${t}</option>`)}</select></div>`;
}
const durations = {};
const appName = (exe) => S.apps[M.exe(exe)] || exe.replace(/\.exe$/i, '');
const what = (x) => x.Kind === 'App' ? appName(x.Value) : x.Value;

// מה שההורה הזה כבר ראה נשמר בטלפון שלו, כך שכל הורה רואה כל התראה
const when = (t) => new Date(t).toLocaleString('he-IL', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' });
const line = (a) => h`<p><span class="muted">${when(a.at)} ${a.pc}</span><br>${a.user}: ${a.text}</p>`;
function alerts() {
  const seen = +localStorage.fgSeen || 0, away = S.computers.filter((c) => c.at && Date.now() - c.at > 3 * 864e5).map((c) => ({ at: c.at + 3 * 864e5, user: c.name, text: `המחשב לא התחבר מאז ${when(c.at)}`, pc: '' }));
  const all = [...S.alerts, ...away].filter((a) => a.at > seen).sort((a, b) => b.at - a.at);
  return all.length > 0 && h`<section class="card hot" id="alerts"><h2>התראות חדשות</h2>${all.slice(0, 5).map(line)}${all.length > 5 && h`<p class="muted">ועוד ${all.length - 5}. כולן מופיעות בדוחות.</p>`}<div class="row">${btn('seen', 'ראיתי', 'main', { at: all[0].at })}</div></section>`;
}

function home() {
  const now = new Date(), today = M.dayKey(now);
  show(h`<div class="row top"><h1>${S.name}</h1><span id="offline" class="bad" hidden>אין חיבור</span></div>
    ${inbox && inboxOn === false && !localStorage.fgNoInbox && h`<section class="card hot"><h2>לקבל הודעות גם כשהאפליקציה סגורה?</h2><p class="muted">על בקשות, משימות והתראות.</p><div class="row">${btn('inboxon', 'כן', 'main')}${btn('inboxno', 'לא עכשיו')}</div></section>`}
    ${S.requests.filter((q) => q.Task).map((q) => h`<section class="card hot"><h2>${q.UserName} סיים/ה משימה: ${q.Reason}</h2><p class="muted">${when(q.At)}</p><div class="row">${btn('reward', `אישור הפרס, ${q.Minutes} דקות`, 'main', { id: q.Id })}${btn('deny', 'דחייה', 'danger', { id: q.Id })}</div></section>`)}
    ${S.requests.filter((q) => !q.Task).map((q) => h`<section class="card hot"><h2>${q.UserName} מבקש/ת: ${M.KINDS[q.Kind]} <bdi>${what(q)}</bdi>${q.Minutes ? `, ${q.Minutes} דקות` : ''}</h2><p>${q.Reason || 'בלי הסבר'}</p>${q.Kind === 'Internet' && q.Value && h`<p class="muted">הבקשה הגיעה ממחשב עם גרסה ישנה: אישור פותח את כל האינטרנט לזמן הזה.</p>`}${/^https?:/.test(q.Link || '') && h`<a href="${q.Link}" target="_blank" rel="noopener noreferrer" dir="ltr">${q.Link}</a>`}<p class="muted">${time(q.At)}</p>
      <div class="row">${[15, 30, 60].map((m) => btn('approve', `${m} דקות`, 'main', { id: q.Id, m }))}${q.Kind === 'Site' && btn('forever', 'לתמיד', '', { u: q.UserId, site: q.Value, id: q.Id })}${btn('deny', 'דחייה', 'danger', { id: q.Id })}</div></section>`)}
    ${!S.computers.length && h`<section class="card hot"><h2>עוד לא חובר מחשב</h2><p>התקינו את Family Guard במחשב, ואז הוסיפו אותו כאן.</p>${btn('code', 'הוספת מחשב', 'main', { kind: 'device' })}</section>`}
    ${S.computers.filter((c) => c.online && c.problem).map((c) => h`<section class="card hot"><h2 class="bad">סינון האתרים לא פועל ב${c.name}</h2><p>${c.problem}</p></section>`)}
    ${S.computers.filter((c) => c.online && c.images).map((c) => h`<section class="card hot"><h2 class="bad">הסתרת התמונות לא פועלת ב${c.name}</h2><p>${c.images}</p></section>`)}
    ${alerts()}
    ${S.users.length > 0 && h`<section class="card"><h2>לכל המשפחה</h2>${controls('*', 'כולם')}</section>`}
    ${S.users.map(({ Policy: p, Hash }) => {
      const used = S.usage[p.Id]?.[today] || 0, quotaMin = p.DailyMinutes?.[M.dayIndex(p, now)], mine = S.rewards.filter((r) => r.UserId === p.Id), saved = mine.filter((r) => !r.UsedDay).reduce((a, r) => a + r.Minutes, 0), max = quotaMin === undefined ? undefined : quotaMin + mine.filter((r) => r.UsedDay === today).reduce((a, r) => a + r.Minutes, 0), week = M.daysBack(now.getDay() + 1).reduce((a, d) => a + (S.usage[p.Id]?.[d] || 0), 0), where = S.computers.filter((c) => c.online && c.user.split(', ').includes(p.DisplayName));
      const extra = S.grants.filter((g) => g.UserId === p.Id);
      return h`<section class="card"><div class="row top"><h2>${p.DisplayName}${p.Role === 'Guest' ? ' (אורח)' : p.Role === 'Parent' ? ' (בלי הגבלות)' : ''}</h2>${where.length > 0 && h`<span class="on">עכשיו: ${where.map((c) => c.name).join(', ')}</span>`}</div>
        <p class="muted">היום ${M.dur(used)}${max !== undefined ? ` מתוך ${M.dur(max)}` : ''}${p.WeeklyMinutes ? ` · השבוע ${M.dur(week)} מתוך ${M.dur(p.WeeklyMinutes)}` : ''}${p.InternetEnabled === false ? ' · בלי אינטרנט' : p.Role === 'Parent' ? '' : { Filter: ' · אתרים מסוננים', Only: ' · רק אתרים מהרשימה' }[p.Sites] || ' · אתרים: בלי סינון'}${p.HomeworkMode ? ' · שיעורי בית' : ''}${p.Enabled === false ? ' · ההגבלות כבויות' : ''}</p>
        ${saved > 0 && h`<p class="muted">פרסים שעוד לא נוצלו: ${M.dur(saved)}</p>`}
        ${extra.map((g) => h`<p class="on">אושר: ${M.KINDS[g.Kind]} <bdi>${what(g)}</bdi> עד ${time(g.Until)}</p>`)}
        ${!Hash && p.Role !== 'Guest' && h`<p class="bad">אין סיסמה, ולכן אי אפשר להיכנס. קבעו אותה בהגדרות.</p>`}
        ${p.Role !== 'Parent' && h`<div class="row">${[15, 30, 60].map((m) => btn('add', `+${m} דק׳`, '', { id: p.Id, m }))}</div>${controls(p.Id, p.DisplayName)}`}
        ${btn('edit', 'הגדרות', 'main', { id: p.Id })}</section>`;
    })}
    ${btn('edit', 'הוספת ילד או אורח', '', { id: '' })}`, true);
  document.getElementById('offline').hidden = online;
}

function editor() {
  const src = S.users.find((u) => u.Policy.Id === view.id), p = src ? { ...M.emptyPolicy(), ...src.Policy } : { ...M.emptyPolicy(), Sites: 'Filter', BlockedTopics: [...M.SAFE_TOPICS], Images: 'Modest' }; view.policy = p;
  const same = (d) => J([p.Hours[d], p.DailyMinutes[d]]) === J([p.Hours[0], p.DailyMinutes[0]]), quota = (Object.keys(p.DailyMinutes).length ? 1 : 0) + (p.WeeklyMinutes ? 2 : 0);
  const pick = (id, label, now, all) => h`<label>${label}<select id="${id}">${all.map(([v, t]) => h`<option value="${v}" ${String(now) === String(v) ? new Html('selected') : ''}>${t}</option>`)}</select></label>`;
  view.lists = { end: p.TimeUpList.map((Exe) => ({ Exe })), hw: p.HomeworkApps.map((Exe) => ({ Exe })), apps: p.Apps.map((a) => ({ Exe: a.Exe, min: a.DailyMinutes ?? '' })) };
  const on = (v) => v && new Html('checked');
  show(h`<h1>${src ? p.DisplayName : 'משתמש חדש'}</h1>
    <section class="card"><label>שם<input id="name" maxlength="30" value="${p.DisplayName}" autocomplete="off"></label>
      <label>סוג<select id="role">${[['Child', 'ילד/ה'], ['Guest', 'אורח, בלי סיסמה'], ['Parent', 'בלי הגבלות']].map(([v, t]) => h`<option value="${v}" ${p.Role === v ? new Html('selected') : ''}>${t}</option>`)}</select></label>
      <label id="pwl">${src?.Hash ? 'סיסמה חדשה (ריק = בלי שינוי)' : 'סיסמה, לפחות 4 תווים'}<input id="pw" type="password" autocomplete="new-password"></label>
      ${pick('ptheme', 'ערכת נושא במחשב', p.Theme, Object.entries(THEMES))}
      <label class="check"><input type="checkbox" id="enabled" ${p.Enabled ? new Html('checked') : ''}>ההגבלות פעילות</label>
      <label class="check"><input type="checkbox" id="net" ${p.InternetEnabled ? new Html('checked') : ''}>אינטרנט מותר</label></section>
    <section class="card"><h2>זמן שימוש</h2>${pick('quota', 'איך סופרים', quota, [[0, 'בלי הגבלת זמן'], [1, 'זמן יומי'], [2, 'זמן שבועי'], [3, 'גם יומי וגם שבועי']])}
      <label id="weekl">דקות בשבוע (מיום ראשון עד שבת)<input id="week" inputmode="numeric" placeholder="600" value="${p.WeeklyMinutes ?? ''}"></label></section>
    <section class="card"><h2>שעות וימים</h2>${pick('by', 'חלוקה', [1, 2, 3, 4].every(same) ? 'group' : 'each', [['group', 'ימי חול, שישי, שבת'], ['each', 'כל יום בנפרד']])}<p class="muted">שעות ריקות = כל היום. אפשר כמה טווחים עם פסיק.</p>
      ${M.DAYS.map((d, i) => { const r = p.Hours[i], ok = !r || r.length > 0; return h`<div class="day" data-day="${i}"><label class="check"><input type="checkbox" id="ok${i}" ${ok ? new Html('checked') : ''}><span id="dn${i}"></span></label>
        <div class="two"><label>שעות פעילות<input id="hr${i}" dir="ltr" placeholder="09:00-19:00" value="${M.formatHours(r)}"></label><label class="mins">דקות ביום<input id="mn${i}" inputmode="numeric" value="${p.DailyMinutes[i] ?? ''}"></label></div></div>`; })}
      <label class="check"><input type="checkbox" id="holy" ${p.HolidaysLikeShabbat ? new Html('checked') : ''}>ערב חג כמו שישי, וחג כמו שבת</label><p class="muted">לפי הלוח העברי. היום מתחלף בחצות.</p>
      <div class="day"><label class="check"><input type="checkbox" id="sbon" ${on(p.ShabbatBefore !== null)}>ביום שישי, השימוש נגמר לפני כניסת שבת</label><label id="sbl">כמה דקות לפני<input id="sb" inputmode="numeric" value="${p.ShabbatBefore ?? 30}"></label>
      <label class="check"><input type="checkbox" id="saon" ${on(p.ShabbatAfter !== null)}>במוצאי שבת, השימוש מתחיל אחרי צאת שבת</label><label id="sal">כמה דקות אחרי<input id="sa" inputmode="numeric" value="${p.ShabbatAfter ?? 30}"></label>
      <p class="muted">${M.coming(S.settings.City)}. את העיר משנים בהגדרות. אחרי צאת שבת נפתח גם אם "שבת" לא מסומנת, ועד אז סגור.</p></div></section>
    <section class="card"><h2>מה קורה כשנגמר הזמן</h2><p class="muted">גם מחוץ לשעות הפעילות. "נעילה עכשיו" נועלת תמיד לגמרי.</p>${pick('end', 'כשנגמר הזמן', p.TimeUp, [['Lock', 'המחשב ננעל, וחוזרים למסך הכניסה'], ['Limit', 'נשארים מחוברים, עם הגבלות']])}
      <div id="endbox" class="list"><label class="check"><input type="checkbox" id="endnet" ${p.TimeUpNoInternet ? new Html('checked') : ''}>האינטרנט מתנתק</label>
      ${pick('endapps', 'תוכנות אחרי שנגמר הזמן', p.TimeUpApps, [['All', 'כל התוכנות נפתחות'], ['Only', 'רק התוכנות שברשימה (לבנה)'], ['Except', 'הכול חוץ מהרשימה (שחורה)']])}
      <div id="l-end" class="list"></div></div></section>
    <section class="card"><h2>אתרים</h2>${pick('sites', 'איך מסננים', p.Sites, [['Off', 'בלי סינון ובלי רישום'], ['Filter', 'חסימה לפי נושאים ורשימות'], ['Only', 'רק אתרים שברשימת המותרים']])}
      <div id="sitebox" class="list"><div id="topics">${Object.entries(M.TOPICS).map(([k, t]) => h`<label class="check"><input type="checkbox" data-topic="${k}" ${on(p.BlockedTopics.includes(k))}>${t}</label>`)}</div>
      <label class="check"><input type="checkbox" id="safe" ${on(p.SafeSearch)}>חיפוש בטוח בגוגל, בבינג וב-DuckDuckGo</label><label class="check"><input type="checkbox" id="tube" ${on(p.SafeYoutube)}>יוטיוב במצב מוגבל</label>
      <label>אתרים מותרים תמיד, אחד בכל שורה<textarea id="yes" dir="ltr" rows="3" placeholder="example.com" autocapitalize="off" autocomplete="off" spellcheck="false">${p.AllowedSites.join('\n')}</textarea></label>
      <label id="nol">אתרים חסומים, אחד בכל שורה<textarea id="no" dir="ltr" rows="3" placeholder="example.com" autocapitalize="off" autocomplete="off" spellcheck="false">${p.BlockedSites.join('\n')}</textarea></label>
      <p class="muted">אתר מותר נפתח גם אם הנושא שלו חסום. האתרים נרשמים בדוח, ושינוי מתחיל לפעול בתוך דקה.</p></div></section>
    <section class="card"><h2>תמונות</h2>${pick('images', 'מה להסתיר', p.Images, Object.entries(M.IMAGES))}<p class="muted">מכסה תמונות לא מתאימות על המסך, בכל דפדפן ובכל תוכנה. הבדיקה במחשב עצמו: שום תמונה לא נשמרת ולא נשלחת. הבדיקה לא מושלמת: לפעמים תמונה רגילה תוסתר, לפעמים תמונה תחמוק, ותמונה חדשה עלולה להיראות לרגע לפני שהיא מוסתרת.</p></section>
    <section class="card"><h2>תוכנות</h2><p class="muted">בלי מספר דקות התוכנה חסומה לגמרי.</p><div id="l-apps" class="list"></div></section>
    <section class="card"><h2>שיעורי בית</h2><p class="muted">רק התוכנות שתבחרו כאן נפתחות. אחרי שתבחרו, הילד יוכל להיכנס לשיעורי בית בעצמו ולחזור. אם הזמן לא נספר, אפשר להמשיך בשיעורי בית גם כשזמן השימוש נגמר, בתוך שעות הפעילות.</p><div id="l-hw" class="list"></div>
      <label class="check"><input type="checkbox" id="hwnet" ${on(p.HomeworkNoInternet)}>האינטרנט מנותק</label>
      <label class="check"><input type="checkbox" id="hwcount" ${on(p.HomeworkCounts)}>הזמן נספר בזמן השימוש היומי והשבועי</label>
      <label class="check"><input type="checkbox" id="hw" ${on(p.HomeworkMode)}>מצב שיעורי בית דלוק תמיד</label></section>
    <section class="card"><h2>משימות ופרסים</h2><p class="muted">הילד מסמן במחשב "עשיתי", אתם מאשרים, והדקות נשמרות לו עד שיבחר להשתמש בהן. הן נוספות למכסה היומית והשבועית של אותו יום, ולא פותחות שעות סגורות, שבת או נעילה.</p>
      <div id="tasks" class="list"></div><p>${btn('addtask', 'הוספת משימה')}</p>
      ${S.rewards.filter((r) => r.UserId === p.Id && !r.UsedDay).map((r) => h`<div class="row top"><span>${r.Text}: ${M.dur(r.Minutes)}</span>${btn('unreward', 'ביטול הפרס', 'danger', { id: r.Id })}</div>`)}</section>
    ${src && btn('remove', 'מחיקת המשתמש', 'danger')}
    <div class="savebar"><p id="err" class="bad" role="alert"></p><div class="row">${btn('save', 'שמירה', 'main')}${btn('go', 'ביטול', '', { to: 'home' })}</div></div>
    <dialog id="picker" aria-label="בחירת תוכנות"><h2>בחירת תוכנות</h2><input id="find" type="search" placeholder="חיפוש לפי שם" aria-label="חיפוש לפי שם" autocomplete="off"><div id="all"></div>
      <label>לא ברשימה? כתבו את שם הקובץ<span class="two"><input id="other" dir="ltr" placeholder="game.exe" autocapitalize="off" autocomplete="off">${btn('other', 'הוספה')}</span></label>${btn('picked', 'סיום', 'main')}</dialog>`);
  view.tasks = structuredClone(p.Tasks || []); drawTasks();
  ['end', 'apps', 'hw'].forEach(drawList); layout();
}
function drawTasks() {
  el('tasks').innerHTML = h`${view.tasks.map((t, i) => h`<div class="task"><input data-task="${i}" data-f="Name" maxlength="60" placeholder="למשל: סידור החדר" aria-label="שם המשימה" value="${t.Name}"><input data-task="${i}" data-f="Minutes" inputmode="numeric" aria-label="דקות" value="${t.Minutes}">${btn('droptask', '✕', '', { i })}
    <label class="check"><input type="checkbox" data-task="${i}" data-f="Once" ${t.Once ? new Html('checked') : ''}>פעם אחת בלבד</label></div>`)}`.s;
}
const el = (id) => document.getElementById(id);
const copyWeek = () => { for (let i = 1; i < 5; i++) { for (const k of ['hr', 'mn']) el(k + i).value = el(k + 0).value; el('ok' + i).checked = el('ok0').checked; } };
/** רשימת התוכנות שנבחרו, בשם הרגיל שלהן. */
function drawList(k) {
  const L = view.lists[k];
  el('l-' + k).innerHTML = h`${!L.length && h`<p class="muted">עוד לא נבחרו תוכנות.</p>`}
    ${k === 'apps' ? L.map((a, i) => h`<div class="app"><span>${appName(a.Exe)}</span><input inputmode="numeric" data-min="${i}" aria-label="דקות ביום, ${appName(a.Exe)}" placeholder="חסום" value="${a.min}">${btn('drop', '✕', '', { k, exe: a.Exe })}</div>`)
      : h`<p class="row">${L.map((a) => btn('drop', `${appName(a.Exe)} ✕`, '', { k, exe: a.Exe }))}</p>`}
    <p>${btn('pick', 'בחירת תוכנות', '', { k })}</p>`.s;
}
function drawAll() {
  const q = el('find').value.trim().toLowerCase(), has = new Set(view.lists[view.pick].map((a) => a.Exe));
  const all = [...new Set([...Object.keys(S.apps), ...has])].map((e) => [e, appName(e)]).filter(([e, n]) => (n + ' ' + e).toLowerCase().includes(q)).sort((a, b) => a[1].localeCompare(b[1], 'he'));
  el('all').innerHTML = h`${all.map(([e, n]) => h`<label class="check"><input type="checkbox" data-exe="${e}" ${has.has(e) ? new Html('checked') : ''}><span>${n} <bdi class="muted" dir="ltr">${e}</bdi></span></label>`)}
    ${!all.length && h`<p class="muted">${Object.keys(S.apps).length ? 'לא נמצאה תוכנה כזאת.' : 'הרשימה מגיעה מהמחשבים. היא תופיע אחרי שמחשב עם גרסה 0.5 ומעלה יתחבר.'}</p>`}`.s;
}
const setApp = (k, exe, on) => { const L = view.lists[k], i = L.findIndex((a) => a.Exe === exe); if (on && i < 0 && exe) L.push({ Exe: exe, min: '' }); if (!on && i >= 0) L.splice(i, 1); drawList(k); };
/** מציג רק את השדות שקשורים למה שנבחר. */
function layout() {
  const group = el('by').value === 'group', holy = el('holy').checked, q = +el('quota').value;
  document.querySelectorAll('[data-day]').forEach((x) => { x.hidden = group && x.dataset.day > 0 && x.dataset.day < 5; });
  M.DAYS.forEach((d, i) => { el('dn' + i).textContent = i === 0 && group ? 'ימי חול (ראשון עד חמישי)' : i === 5 && holy ? 'שישי וערב חג' : i === 6 && holy ? 'שבת וחג' : 'יום ' + d; });
  document.querySelectorAll('.mins').forEach((x) => { x.hidden = !(q & 1); }); el('weekl').hidden = !(q & 2);
  el('endbox').hidden = el('end').value === 'Lock'; el('l-end').hidden = el('endapps').value === 'All';
  el('sitebox').hidden = el('sites').value === 'Off'; el('topics').hidden = el('nol').hidden = el('sites').value !== 'Filter';
  el('sbl').hidden = !el('sbon').checked; el('sal').hidden = !el('saon').checked;
}

async function save() {
  const v = (id) => document.getElementById(id), err = v('err'), p = structuredClone(view.policy), src = S.users.find((u) => u.Policy.Id === p.Id); err.textContent = '';
  try {
    p.DisplayName = v('name').value.trim(); p.Role = v('role').value; p.Enabled = v('enabled').checked; p.InternetEnabled = v('net').checked;
    if (!p.DisplayName) throw new Error('צריך שם');
    if (S.users.some((u) => u.Policy.Id !== p.Id && u.Policy.DisplayName === p.DisplayName)) throw new Error('כבר יש משתמש בשם הזה');
    const q = +v('quota').value; if (v('by').value === 'group') copyWeek();
    p.Hours = {}; p.DailyMinutes = {}; p.HolidaysLikeShabbat = v('holy').checked;
    M.DAYS.forEach((d, i) => {
      if (!v('ok' + i).checked) { p.Hours[i] = []; return; }
      const r = M.parseHours(v('hr' + i).value), n = M.number(v('mn' + i).value, 'יום ' + d, 1440);
      if (r.length) p.Hours[i] = r; if (n !== null && q & 1) p.DailyMinutes[i] = n;
    });
    if (q & 1 && !Object.keys(p.DailyMinutes).length) throw new Error('צריך לכתוב כמה דקות ביום');
    p.WeeklyMinutes = q & 2 ? M.number(v('week').value, 'דקות בשבוע') : null;
    if (q & 2 && p.WeeklyMinutes === null) throw new Error('צריך לכתוב כמה דקות בשבוע');
    Object.assign(p, { TimeUp: v('end').value, TimeUpNoInternet: v('endnet').checked, TimeUpApps: v('endapps').value, TimeUpList: view.lists.end.map((a) => a.Exe) });
    if (p.TimeUp === 'Limit' && p.TimeUpApps !== 'All' && !p.TimeUpList.length) throw new Error('כשנגמר הזמן: צריך לבחור לפחות תוכנה אחת ברשימה');
    p.Apps = view.lists.apps.map((a) => ({ Exe: a.Exe, DailyMinutes: M.number(String(a.min), appName(a.Exe), 1440) }));
    Object.assign(p, { HomeworkMode: v('hw').checked, HomeworkApps: view.lists.hw.map((a) => a.Exe), HomeworkNoInternet: v('hwnet').checked, HomeworkCounts: v('hwcount').checked, Theme: v('ptheme').value });
    if (p.HomeworkMode && !p.HomeworkApps.length) throw new Error('שיעורי בית: צריך לבחור לפחות תוכנה אחת');
    Object.assign(p, { Images: v('images').value, Sites: v('sites').value, SafeSearch: v('safe').checked, SafeYoutube: v('tube').checked, BlockedTopics: [...document.querySelectorAll('[data-topic]:checked')].map((x) => x.dataset.topic), AllowedSites: M.sites(v('yes').value), BlockedSites: M.sites(v('no').value) });
    if (p.Sites === 'Only' && !p.AllowedSites.length) throw new Error('אתרים: צריך לכתוב לפחות אתר אחד ברשימת המותרים');
    const shabbat = (on, id) => { if (!v(on).checked) return null; const n = M.number(v(id).value, 'זמני שבת', 1440); if (n === null) throw new Error('זמני שבת: צריך לכתוב כמה דקות'); return n; };
    p.Tasks = view.tasks.filter((t) => t.Name.trim()).map((t) => { const Minutes = M.number(String(t.Minutes), `המשימה "${t.Name}"`, 600); if (!Minutes) throw new Error(`המשימה "${t.Name}": צריך לכתוב כמה דקות`); return { ...t, Name: t.Name.trim(), Minutes }; });
    p.ShabbatBefore = shabbat('sbon', 'sb'); p.ShabbatAfter = shabbat('saon', 'sa');
    const pw = v('pw').value; let Hash = src?.Hash ?? null;
    if (p.Role === 'Guest') Hash = null;
    else if (pw) { if (pw.length < 4) throw new Error('הסיסמה צריכה לפחות 4 תווים'); Hash = await M.hashPassword(pw); }
    else if (!Hash) throw new Error('צריך לקבוע סיסמה. רק לאורח אין סיסמה');
    await live({ [`users/${p.Id}`]: J({ Policy: p, Hash }) });
    toast('נשמר, ומתעדכן במחשבים'); go('home');
  } catch (e) { err.textContent = /permission/i.test(e.message) ? 'אין הרשאה' : e.message; }
}

let period = 7, loaded = 0;                        // כמה ימים מוצגים, וכמה ימים כבר נטענו
async function reports() {
  const need = M.needDays(period);
  if (!history || loaded < need) {
    show(h`<h1>דוחות</h1><p class="center">טוען...</p>`, true);
    const from = (k, n) => get(query(ref(db, path(k)), orderByKey(), startAt(M.daysBack(n).at(-1))));
    try { const [a, b] = (await Promise.all([from('history', need), from('audit', 3)])).map((s) => s.val() || {}); if (need < M.needDays(period)) return; [history, audit, loaded] = [a, b, need]; } catch (e) { fail(e); return; }
    if (view.name !== 'reports') return;
  }
  const names = Object.fromEntries(S.computers.map((c) => [c.id, c.name])), short = (m) => m < 1 ? '' : m < 60 ? Math.round(m) : `${Math.floor(Math.round(m) / 60)}:${String(Math.round(m) % 60).padStart(2, '0')}`;
  const log = Object.values(audit).flatMap((d) => Object.entries(d).flatMap(([dev, es]) => Object.values(es).map((e) => ({ ...M.parse(e), pc: names[dev] || '' })))).sort((a, b) => Date.parse(b.At) - Date.parse(a.At)).slice(0, 100);
  show(h`<div class="row top"><h1>דוחות</h1>${btn('refresh', 'רענון')}</div>
    <div class="tabs">${Object.entries(M.PERIODS).map(([n, t]) => h`<button type="button" data-act="period" data-n="${n}" class="${+n === period ? 'main' : ''}" aria-pressed="${+n === period}">${t}</button>`)}</div><p class="muted">מכל המחשבים. המידע נשמר 60 יום.</p>
    ${S.users.filter((u) => u.Policy.Role !== 'Parent').map(({ Policy: p }) => { const r = M.report(history, p.Id, period), top = Math.max(60, ...r.bars.map((x) => x.minutes)), diff = M.compare(r.total, r.before, period); return h`<section class="card"><h2>${p.DisplayName}</h2><p>סה״כ ${M.dur(r.total)}${period > 1 && r.active > 0 && `, בממוצע ${M.dur(r.total / r.active)} ליום שימוש`}${r.homework > 0 && `, ועוד ${M.dur(r.homework)} שיעורי בית שלא נספרו`}</p>${diff && h`<p class="muted">${diff}</p>`}
      ${r.total > 0 && r.bars.length > 0 && h`<div class="bars" role="img" aria-label="${r.bars.map((x) => `${x.label} ${M.dur(x.minutes)}`).join(', ')}" style="grid-template-columns:repeat(${r.bars.length},1fr)">${r.bars.map((x) => h`<div><span>${short(x.minutes)}</span><i style="height:${Math.round(x.minutes / top * 70)}px"></i><span>${x.label}</span></div>`)}</div>`}
      <div class="list">${r.apps.slice(0, 10).map(([a, m]) => h`<div><bdi>${appName(a)}</bdi><span class="muted">${M.dur(m)}</span></div>`)}</div>
      ${r.hidden > 0 && h`<p>תמונות שהוסתרו: ${r.hidden}</p>`}
      ${r.sites.length > 0 && h`<h3>אתרים שנפתחו</h3><p dir="ltr">${r.sites.slice(0, 40).join(' · ')}</p>`}
      ${r.blocked.length > 0 && h`<h3>אתרים שנחסמו</h3><p class="muted">גם אתרים שדף אחר ניסה לטעון ברקע, בלי שהילד פתח אותם.</p><div class="list">${r.blocked.slice(0, 20).map(([s, why]) => h`<div class="site"><span><bdi>${s}</bdi> <span class="muted">${why}</span></span>${p.AllowedSites?.includes(s) ? h`<span class="on">מותר</span>` : btn('forever', 'לאשר לתמיד', '', { u: p.Id, site: s })}</div>`)}</div>`}</section>`; })}
    ${S.alerts.length > 0 && h`<section class="card"><h2>התראות מהשבוע האחרון</h2><div class="list">${S.alerts.map(line)}</div></section>`}
    <section class="card"><h2>יומן, 3 ימים</h2><div class="list">${log.map((e) => h`<p class="muted">${new Date(e.At).toLocaleString('he-IL', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })} ${e.pc} · ${e.User}: ${e.Text}</p>`)}</div></section>`, true);
}

function settings() {
  show(h`<h1>הגדרות</h1>
    <section class="card"><h2>מחשבים</h2>${S.computers.map((c) => h`<div class="row top"><span>${c.name}<br><span class="muted">${c.online ? `מחובר${c.user ? ', ' + c.user : ''}` : c.at ? `לא מחובר מאז ${new Date(c.at).toLocaleString('he-IL', { dateStyle: 'short', timeStyle: 'short' })}` : 'עוד לא התחבר'}</span></span>${btn('unpc', 'הסרה', 'danger', { id: c.id, name: c.name })}</div>`)}
      ${btn('code', 'הוספת מחשב', 'main', { kind: 'device' })}</section>
    ${networks()}
    <section class="card"><h2>הורים</h2>${S.parents.map((p) => h`<div class="row top"><bdi>${p.email}</bdi>${p.id === user.uid ? h`<span class="muted">זה אתם</span>` : btn('unparent', 'הסרה', 'danger', { id: p.id, name: p.email })}</div>`)}${btn('code', 'הוספת הורה', '', { kind: 'parent' })}</section>
    ${view.code && h`<section class="card hot"><h2>${view.kind === 'device' ? 'קוד לחיבור מחשב' : 'קוד להורה השני'}</h2><p class="code">${view.code.slice(0, 4)}-${view.code.slice(4)}</p><p>${view.kind === 'device' ? 'במחשב: Family Guard, כניסת הורים, הגדרות, "אפליקציית ההורים בטלפון". הקלידו את הקוד.' : 'בטלפון השני: נכנסים עם Google ומקלידים את הקוד בהצטרפות. לתת רק להורה השני!'}</p><p class="muted">בתוקף עד ${time(view.exp)}, לשימוש אחד.</p></section>`}
    <section class="card"><h2>במחשבים</h2><label>אזהרות לפני סיום הזמן, בדקות<input id="warn" dir="ltr" value="${S.settings.WarnMinutes.join(', ')}"></label>
      <label>אחרי מצב שינה, מסך כבוי או נעילה<select id="away"><option value="1">חוזרים למסך הכניסה</option><option value="" ${S.settings.SignOutOnAway ? '' : new Html('selected')}>ממשיכים עם המשתמש האחרון</option></select></label>
      <label>העיר לזמני שבת<select id="city">${M.CITIES.map((c) => h`<option ${S.settings.City === c.name ? new Html('selected') : ''}>${c.name}</option>`)}</select></label><p class="muted">${M.coming(S.settings.City)}</p>${btn('saveset', 'שמירה', 'main')}</section>
    <section class="card"><label>ערכת נושא בטלפון<select id="theme">${Object.entries(THEMES).map(([k, t]) => h`<option value="${k}" ${document.documentElement.dataset.theme === k ? new Html('selected') : ''}>${t}</option>`)}</select></label></section>
    ${inboxCard()}
    ${updateCard()}
    <section class="card"><p class="muted">מחוברים בתור <bdi>${user.email}</bdi></p>${btn('logout', 'יציאה מהחשבון')}</section>`, true);
}

// ---------- רשתות עם נטפרי, רימון וכדומה ----------
function networks() {
  const now = new Map(); for (const c of S.computers) if (c.net?.Id) { const n = now.get(c.net.Id) || { ...c.net, pcs: [] }; n.pcs.push(c.name); n.Detected ||= c.net.Detected; now.set(c.net.Id, n); }
  for (const m of S.settings.Networks || []) if (!now.has(m.Id)) now.set(m.Id, { Id: m.Id, Name: m.Name, Detected: '', pcs: [] });
  view.nets = [...now.values()];
  return h`<section class="card"><h2>רשת עם נטפרי, רימון או סינון אחר</h2><p class="muted">ברשת מסומנת Family Guard משאיר לספק את מה שהוא חוסם ממילא (תוכן למבוגרים, הימורים, סמים, היכרויות, הורדות פיראטיות וחיפוש בטוח). שאר הנושאים, הרשימות, הזמנים והדוחות ממשיכים כרגיל. ברשת אחרת הסינון המלא חוזר לבד.</p>
    ${view.nets.map((n, i) => { const m = (S.settings.Networks || []).find((x) => x.Id === n.Id), v = m ? m.Provider : 'auto', opt = (k, t) => h`<option value="${k}" ${v === k ? new Html('selected') : ''}>${t}</option>`; return h`<div class="day"><label>${n.Name}${n.pcs.length > 0 && ` (${n.pcs.join(', ')})`}<select data-net="${i}">${opt('auto', `אוטומטי (${n.Detected ? 'זוהה ' + (M.PROVIDERS[n.Detected] || n.Detected) : 'לא זוהה סינון'})`)}${opt('', 'אין סינון ברשת הזאת')}${Object.entries(M.PROVIDERS).map(([k, t]) => opt(k, t))}</select></label>
      <label class="check"><input type="checkbox" data-too="${i}" ${m?.FilterToo ? new Html('checked') : ''}>לסנן גם כאן את כל הנושאים</label></div>`; })}
    ${view.nets.length ? btn('savenet', 'שמירת הרשתות', 'main') : h`<p>הרשת תופיע כאן אחרי שמחשב עם גרסה 0.6 ומעלה יתחבר.</p>`}</section>`;
}

// ---------- עדכון ----------
let latest = null;                                  // { version, apk } ממה שפורסם
async function checkUpdate() { try { latest = await (await fetch(`${SITE}version.json?t=${Date.now()}`, { cache: 'no-store' })).json(); } catch { latest = null; } }
function updateCard() {
  const ios = /iphone|ipad|macintosh/i.test(navigator.userAgent) && navigator.maxTouchPoints > 1, fresh = latest?.apk && M.newer(latest.version, VERSION);
  return h`<section class="card"><h2>עדכון האפליקציה</h2><p class="muted">הגרסה בטלפון: ${VERSION}</p>
    ${native ? h`${fresh && h`<p class="on">יש גרסה חדשה: ${latest.version}</p>`}${btn('update', 'הורדת עדכון', fresh ? 'main' : '')}`
      : h`<p>הדף הזה מתעדכן לבד בכל פתיחה.</p>${!ios && btn('update', 'הורדת האפליקציה לאנדרואיד (APK)')}`}</section>`;
}

// ---------- פעולות ----------
const acts = {
  async update() {
    await checkUpdate();
    if (!latest) return toast('אין חיבור לשרת ההורדות');
    if (!latest.apk?.startsWith(DOWNLOADS)) return toast('קובץ APK עוד לא פורסם');
    if (native && !M.newer(latest.version, VERSION)) return toast('זו הגרסה האחרונה');
    location.href = latest.apk;                     // באנדרואיד נפתח בדפדפן, וההורדה מתחילה
  },
  async login() {
    if (native) {
      await SocialLogin.initialize({ google: { webClientId: GOOGLE, skipAuthOnlyAuthorizationAfterSignIn: true } });
      let r; try { r = await SocialLogin.login({ provider: 'google', options: {} }); } catch (e) { if (/cancel/i.test(e?.message)) return; throw e; }
      const token = r?.result?.idToken; if (!token) throw new Error('לא התקבל אישור מ-Google');
      return signInWithCredential(auth, GoogleAuthProvider.credential(token));
    }
    const p = new GoogleAuthProvider(); p.setCustomParameters({ prompt: 'select_account' });
    try { await signInWithPopup(auth, p); } catch (e) {
      if (/popup-blocked|not-supported/.test(e.code)) await signInWithRedirect(auth, p);
      else if (!/popup-closed|cancelled-popup/.test(e.code)) throw e;
    }
  },
  async logout() { if (inbox) { await inbox.disable(); inboxOn = false; told = ''; } await signOut(auth); },
  go: (d) => { if (d.to === 'reports') history = null; go(d.to); },
  refresh: () => { history = null; render(); },
  period: (d) => { period = +d.n; render(); },
  seen: (d) => { localStorage.fgSeen = d.at; render(); },
  async create() {
    const name = document.getElementById('fname').value.trim(); if (!name) return toast('צריך שם למשפחה');
    const id = M.newId(); await set(ref(db, `families/${id}`), { name, parents: { [user.uid]: { email: user.email } } }); await set(ref(db, `userFamilies/${user.uid}/${id}`), true);
  },
  async join() {
    const code = M.cleanCode(document.getElementById('pcode').value), c = code.length === 8 && (await get(ref(db, `joinCodes/${code}`))).val();
    if (!c || c.kind !== 'parent' || c.exp < Date.now()) return toast('הקוד לא נכון או שפג תוקפו');
    await set(ref(db, `families/${c.fid}/parents/${user.uid}`), { email: user.email, code });
    await set(ref(db, `userFamilies/${user.uid}/${c.fid}`), true); await set(ref(db, `joinCodes/${code}`), null);
  },
  async code(d) {
    const code = M.newCode(), exp = Date.now() + 10 * 60000;
    await set(ref(db, `joinCodes/${code}`), { fid, kind: d.kind, exp }); go('settings', { code, exp, kind: d.kind });
    document.querySelector('.code')?.scrollIntoView({ block: 'center' });
  },
  async approve(d) { const q = S.requests.find((x) => x.Id === d.id), g = M.grant(q.UserId, +d.m, q.Kind, q.Value); await live({ [`grants/${g.Id}`]: J(g), [`requests/${q.Id}`]: null }); toast(`אושר ל${q.UserName}`); },
  async forever(d) {
    const u = S.users.find((x) => x.Policy.Id === d.u); if (!u) return toast('המשתמש לא נמצא');
    const p = { ...M.emptyPolicy(), ...u.Policy }; if (p.Sites === 'Off') p.Sites = 'Filter';
    p.AllowedSites = [...new Set([...p.AllowedSites, d.site])]; p.BlockedSites = p.BlockedSites.filter((x) => x !== d.site);
    await live({ [`users/${p.Id}`]: J({ ...u, Policy: p }), ...(d.id ? { [`requests/${d.id}`]: null } : {}) }); toast(`${d.site} אושר לתמיד`); if (view.name === 'reports') render();
  },
  async savenet() {
    const Networks = view.nets.flatMap((n, i) => { const v = document.querySelector(`[data-net="${i}"]`).value; return v === 'auto' ? [] : [{ Id: n.Id, Name: n.Name, Provider: v, FilterToo: !!v && document.querySelector(`[data-too="${i}"]`).checked }]; });
    await live({ settings: J({ ...S.settings, Networks }) }); toast('נשמר');
  },
  async reward(d) { const q = S.requests.find((x) => x.Id === d.id); if (!q) return toast('הבקשה כבר טופלה'); await live(M.reward(S, q)); toast(`${q.Minutes} דקות נשמרו ל${q.UserName}`); },
  async unreward(d, b) { await live({ [`rewards/${d.id}`]: null }); b.closest('.row').remove(); toast('הפרס בוטל'); },
  addtask() { view.tasks.push({ Id: M.newId(), Name: '', Minutes: 15, Once: false }); drawTasks(); document.querySelector('.task:last-child input').focus(); },
  droptask(d) { view.tasks.splice(+d.i, 1); drawTasks(); },
  async inboxon() {
    inboxOn = (await inbox.enable({ ...inboxLogin(), known: M.known(raw.live) })).on; render();
    toast(inboxOn ? 'ההודעות פועלות' : 'אנדרואיד לא נתן רשות להודעות. אפשר לאשר בהגדרות הטלפון: אפליקציות, Family Guard, התראות');
  },
  async inboxoff() { await inbox.disable(); inboxOn = false; localStorage.fgNoInbox = 1; render(); },
  inboxno() { localStorage.fgNoInbox = 1; render(); },
  inboxtest: () => inbox.test(),
  async deny(d) { await live({ [`requests/${d.id}`]: null }); toast('נדחה'); },
  async add(d) { const g = M.grant(d.id, +d.m); await live({ [`grants/${g.Id}`]: J(g) }); toast(`נוספו ${d.m} דקות מעכשיו`); },
  async override(d) { const m = d.m === '0' ? 0 : durations[d.id] || 60; await live({ [`overrides/${d.k}/${d.id}`]: m ? J(M.override(d.id, m)) : null }); toast(m ? 'בוצע' : 'בוטל'); },
  edit: (d) => go('user', { id: d.id }),
  pick: (d) => { view.pick = d.k; el('find').value = el('other').value = ''; drawAll(); el('picker').showModal(); },
  drop: (d) => setApp(d.k, d.exe, false),
  other: () => { setApp(view.pick, M.exe(el('other').value), true); el('other').value = ''; drawAll(); },
  picked: () => el('picker').close(),
  save,
  async remove() { if (!confirm(`למחוק את ${view.policy.DisplayName} מכל המחשבים?`)) return; await live({ [`users/${view.policy.Id}`]: null }); toast('נמחק'); go('home'); },
  async unpc(d) { if (!confirm(`להסיר את "${d.name}"? ההגבלות האחרונות יישארו בו, אבל הוא לא יתעדכן יותר.`)) return; await set(ref(db, path(`devices/${d.id}`)), null); await live({ [`status/${d.id}`]: null, [`apps/${d.id}`]: null, [`alerts/${d.id}`]: null }); toast('הוסר'); },
  async unparent(d) { if (confirm(`להסיר את ${d.name} מניהול המשפחה?`)) await set(ref(db, path(`parents/${d.id}`)), null); },
  async saveset() {
    const w = document.getElementById('warn').value.split(',').map((s) => s.trim()).filter(Boolean);
    if (w.some((x) => !/^\d+$/.test(x) || +x < 1 || +x > 120)) return toast('אזהרות: מספרים בין 1 ל-120');
    await live({ settings: J({ ...S.settings, City: el('city').value, WarnMinutes: [...new Set(w.map(Number))].sort((a, b) => b - a), SignOutOnAway: !!document.getElementById('away').value }) }); toast('נשמר');
  },
};
document.addEventListener('click', async (e) => {
  const b = e.target.closest('[data-act]'); if (!b || b.disabled) return;
  b.disabled = true; try { await acts[b.dataset.act](b.dataset, b); } catch (x) { fail(x); } finally { b.disabled = false; }
});
document.addEventListener('change', (e) => { if (e.target.id === 'sites' && e.target.value === 'Filter' && view.policy.Sites === 'Off' && !document.querySelector('[data-topic]:checked')) M.SAFE_TOPICS.forEach((t) => { document.querySelector(`[data-topic=${t}]`).checked = true; }); if (e.target.id === 'theme') theme(e.target.value); if (e.target.id === 'by' && e.target.value === 'each') copyWeek(); if (['by', 'holy', 'quota', 'end', 'endapps', 'sbon', 'saon', 'sites'].includes(e.target.id)) layout(); if (e.target.dataset.exe) setApp(view.pick, e.target.dataset.exe, e.target.checked); if (e.target.dataset.dur) durations[e.target.dataset.dur] = +e.target.value; });

document.addEventListener('input', (e) => { if (e.target.id === 'find') drawAll(); const k = e.target.dataset; if (k.task) view.tasks[k.task][k.f] = k.f === 'Once' ? e.target.checked : e.target.value; if (e.target.dataset.min) view.lists.apps[e.target.dataset.min].min = e.target.value; });

start();
if ('serviceWorker' in navigator && !emu && !native) navigator.serviceWorker.register('sw.js');
checkUpdate().then(() => { if (native && latest?.apk && M.newer(latest.version, VERSION)) toast('יש גרסה חדשה. ההורדה בהגדרות'); });
