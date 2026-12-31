// לוגיקה בלי מסך ובלי רשת. המבנה זהה למה שהמחשב שומר (src/Core/Models.cs)
export const DAYS = ['ראשון', 'שני', 'שלישי', 'רביעי', 'חמישי', 'שישי', 'שבת'];
export const KINDS = { Time: 'עוד זמן', App: 'תוכנה', Internet: 'אינטרנט', Site: 'אתר', Images: 'הצגת תמונות' };
// אותן רמות כמו ImageLevel ב-src/Core/Models.cs
export const IMAGES = { Off: 'לא להסתיר', Nudity: 'עירום בלבד', Modest: 'גם לבוש חושף, כמו בגדי ים (מומלץ)', Strict: 'גם לבוש צמוד. מסתיר הרבה תמונות רגילות' };
// אותם נושאים כמו ב-src/Core/Topics.cs
export const TOPICS = { adult: 'תוכן למבוגרים', gambling: 'הימורים', drugs: 'סמים ואלכוהול', dating: 'היכרויות', piracy: 'הורדות פיראטיות', social: 'רשתות חברתיות', video: 'וידאו וסרטים', games: 'משחקים', chat: 'צ׳אט ושיחות', ai: 'בינה מלאכותית', news: 'חדשות', shopping: 'קניות' };
export const SAFE_TOPICS = ['adult', 'gambling', 'drugs', 'dating', 'piracy'];
export const PROVIDERS = { netfree: 'נטפרי', rimon: 'רימון / נטספארק', etrog: 'אתרוג', other: 'סינון אחר' };
/** מה שהוקלד או הודבק ← שם אתר. null = לא אתר. */
export function site(text) {
  let s = text.trim().toLowerCase(); if (!s) return null;
  try { s = new URL(s.includes('://') ? s : 'https://' + s).hostname; } catch { return null; }
  if (s.startsWith('www.') && s.split('.').length > 2) s = s.slice(4);
  return /^([a-z0-9_]([a-z0-9_-]*[a-z0-9_])?\.)+[a-z][a-z0-9-]*[a-z0-9]$/.test(s) ? s : null;
}
export const sites = (text) => [...new Set(text.split(/[\s,]+/).filter(Boolean).map((x) => { const s = site(x); if (!s) throw new Error(`"${x}" לא נראה כמו כתובת של אתר. דוגמה: example.com`); return s; }))];
export const newId = () => [...crypto.getRandomValues(new Uint8Array(16))].map((b) => b.toString(16).padStart(2, '0')).join('');
export const newCode = () => {
  const abc = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789'; let s = '';
  while (s.length < 8) { const b = crypto.getRandomValues(new Uint8Array(1))[0]; if (b < 248) s += abc[b % 31]; }
  return s;
};
export const cleanCode = (s) => s.toUpperCase().replace(/[^A-Z0-9]/g, '');
export const dayKey = (d = new Date()) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
export const daysBack = (n, from = new Date()) => Array.from({ length: n }, (_, i) => dayKey(new Date(from.getFullYear(), from.getMonth(), from.getDate() - i)));
export const dur = (m) => { m = Math.round(m); return m < 60 ? `${m} דק׳` : m % 60 ? `${Math.floor(m / 60)} שע׳ ו-${m % 60} דק׳` : `${m / 60} שע׳`; };
// חגים לפי הלוח העברי, אותו חישוב כמו ב-src/Core/HebrewDays.cs: חג כמו שבת, ערב חג כמו שישי
const heb = new Intl.DateTimeFormat('en-u-ca-hebrew', { day: 'numeric', month: 'long' });
const HOLIDAYS = { Tishri: [1, 2, 10, 15, 22], Nisan: [15, 21], Sivan: [6] };
const isHoliday = (d) => { const p = Object.fromEntries(heb.formatToParts(d).map((x) => [x.type, x.value])); return !!HOLIDAYS[p.month]?.includes(+p.day); };
export function dayIndex(p, d = new Date()) {
  const day = d.getDay(), noon = (n) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n, 12);
  if (p.HolidaysLikeShabbat === false || day === 6) return day;
  return isHoliday(noon(0)) ? 6 : isHoliday(noon(1)) ? 5 : day;
}
// כניסת שבת וצאת שבת, אותו חישוב כמו ב-src/Core/Shabbat.cs: שם, רוחב, אורך, דקות הדלקה לפני השקיעה
export const CITIES = [['ירושלים', 31.778, 35.235, 40], ['תל אביב', 32.08, 34.78], ['חיפה', 32.79, 34.99, 30], ['באר שבע', 31.25, 34.79], ['אילת', 29.56, 34.95], ['אריאל', 32.10, 35.17], ['אשדוד', 31.80, 34.65], ['אשקלון', 31.67, 34.57], ['בית שמש', 31.75, 34.99],
  ['ביתר עילית', 31.70, 35.12], ['בני ברק', 32.08, 34.83], ['דימונה', 31.07, 35.03], ['חדרה', 32.43, 34.92], ['טבריה', 32.79, 35.53], ['מודיעין', 31.90, 35.01], ['נהריה', 33.01, 35.10], ['נתניה', 32.33, 34.86], ['עפולה', 32.61, 35.29], ['פתח תקווה', 32.09, 34.89],
  ['צפת', 32.97, 35.50], ['קריית שמונה', 33.21, 35.57], ['רחובות', 31.89, 34.81]].map(([name, lat, lon, candles = 20]) => ({ name, lat, lon, candles }));
export const city = (name) => CITIES.find((c) => c.name === name) || CITIES[0];
function sunDown(y, mon, d, c, zenith) {
  const { sin, cos, tan, asin, acos, PI } = Math, R = PI / 180, t = ((Date.UTC(y, mon, d) - Date.UTC(2000, 0, 1)) / 864e5 + 1 / 6) / 36525;
  const l = (280.46646 + t * 36000.76983) % 360 * R, m = (357.52911 + t * 35999.05029) * R, e = 0.016708634 - t * 0.000042037, om = (125.04 - 1934.136 * t) * R;
  const sun = l + ((1.914602 - 0.004817 * t) * sin(m) + 0.019993 * sin(2 * m) + 0.000289 * sin(3 * m) - 0.00569 - 0.00478 * sin(om)) * R;
  const tilt = (23.43929 - 0.0130042 * t + 0.00256 * cos(om)) * R, dec = asin(sin(tilt) * sin(sun)), k = tan(tilt / 2) ** 2;
  const eq = 4 / R * (k * sin(2 * l) - 2 * e * sin(m) + 4 * e * k * sin(m) * cos(2 * l) - 0.5 * k * k * sin(4 * l) - 1.25 * e * e * sin(2 * m));
  return 720 - 4 * c.lon - eq + 4 * acos(cos(zenith * R) / (cos(c.lat * R) * cos(dec)) - tan(c.lat * R) * tan(dec)) / R;
}
/** בדקות UTC מחצות. */
export const entryUtc = (d, c) => Math.floor(sunDown(d.getFullYear(), d.getMonth(), d.getDate(), c, 90.833) - c.candles);
export const exitUtc = (d, c) => Math.ceil(sunDown(d.getFullYear(), d.getMonth(), d.getDate(), c, 98.5));
export function coming(name, now = new Date()) {
  const c = city(name), day = (n) => new Date(now.getFullYear(), now.getMonth(), now.getDate() + n), sat = 6 - now.getDay();
  const at = (d, m) => new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()) + m * 60000).toLocaleTimeString('he-IL', { hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Jerusalem' });
  return `השבת הקרובה ב${c.name}: כניסה ${at(day(sat - 1), entryUtc(day(sat - 1), c))}, יציאה ${at(day(sat), exitUtc(day(sat), c))}`;
}
export const newer = (a, b) => { const [x, y] = [a, b].map((v) => v.split('.').map(Number)); for (let i = 0; i < 3; i++) if ((x[i] || 0) !== (y[i] || 0)) return (x[i] || 0) > (y[i] || 0); return false; };

export const parse = (s) => { try { return JSON.parse(s); } catch { return null; } };
export const exe = (s) => { s = s.trim().toLowerCase(); return !s || s.endsWith('.exe') ? s : s + '.exe'; };

const hm = (m) => `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;
export const formatHours = (r) => (r || []).map((x) => `${hm(x.Start)}-${hm(x.End)}`).join(', ');
export function parseHours(text) {
  return text.split(',').map((s) => s.trim()).filter(Boolean).map((part) => {
    const m = /^(\d{1,2})(?::(\d{2}))?\s*-\s*(\d{1,2})(?::(\d{2}))?$/.exec(part);
    const a = m && +m[1] * 60 + +(m[2] || 0); let b = m && +m[3] * 60 + +(m[4] || 0);
    if (!m || +(m[2] || 0) > 59 || +(m[4] || 0) > 59 || a > 1440 || b > 1440) throw new Error(`לא הצלחתי להבין את השעות "${part}". דוגמה: 15:00-18:00`);
    if (b === 0) b = 1440;
    if (a >= b) throw new Error(`שעת הסיום צריכה להיות אחרי שעת ההתחלה: ${part}`);
    return { Start: a, End: b };
  });
}
export function number(text, what, max = 10080) {
  if (!text.trim()) return null;
  if (!/^\d+$/.test(text.trim()) || +text > max) throw new Error(`${what}: צריך לכתוב מספר דקות`);
  return +text;
}

/** אותו גיבוב כמו במחשב (Passwords.cs), כדי שהילד יוכל להיכנס עם סיסמה שנקבעה בטלפון. הסיסמה עצמה לא נשלחת. */
export async function hashPassword(pw, iterations = 210000) {
  const b64 = (b) => btoa(String.fromCharCode(...new Uint8Array(b)));
  const salt = crypto.getRandomValues(new Uint8Array(16));
  const key = await crypto.subtle.importKey('raw', new TextEncoder().encode(pw), 'PBKDF2', false, ['deriveBits']);
  return `${iterations}.${b64(salt)}.${b64(await crypto.subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-512', salt, iterations }, key, 256))}`;
}

/** מה שמגיע מהענן ← מבנה נוח למסך. */
export function read(fam, now = Date.now()) {
  const L = fam?.live || {}, vals = (o) => Object.entries(o || {}).map(([id, v]) => [id, parse(v)]).filter(([, v]) => v);
  const future = (v) => Date.parse(v.Until) > now;
  const over = (k) => Object.fromEntries(vals(L.overrides?.[k]).filter(([, v]) => future(v)).map(([id, v]) => [id, Date.parse(v.Until)]));
  const usage = {};
  for (const [day, users] of Object.entries(L.usage || {})) for (const [u, devs] of Object.entries(users)) for (const [, v] of vals(devs)) ((usage[u] ??= {})[day] = (usage[u][day] || 0) + (v.Minutes || 0));
  return {
    name: fam?.name || '',
    users: vals(L.users).filter(([, v]) => v.Policy).map(([, v]) => v).sort((a, b) => (a.Policy.Role === 'Guest') - (b.Policy.Role === 'Guest') || a.Policy.DisplayName.localeCompare(b.Policy.DisplayName, 'he')),
    apps: Object.assign({}, ...vals(L.apps).map(([, v]) => v).filter((v) => typeof v === 'object')),
    settings: { WarnMinutes: [5, 1], SignOutOnAway: true, City: CITIES[0].name, Networks: [], ...parse(L.settings) },
    requests: vals(L.requests).map(([, v]) => v).sort((a, b) => Date.parse(a.At) - Date.parse(b.At)),
    grants: vals(L.grants).map(([, v]) => v).filter(future),
    rewards: vals(L.rewards).map(([, v]) => v),
    alerts: Object.entries(L.alerts || {}).flatMap(([id, v]) => [].concat(parse(v) || []).filter((a) => a?.At && now - Date.parse(a.At) < 7 * 864e5).map((a) => ({ at: Date.parse(a.At), user: a.User, text: a.Text, pc: fam?.devices?.[id]?.name || '' }))).sort((a, b) => b.at - a.at),
    pause: over('pause'), lock: over('lock'), nonet: over('nonet'), usage,
    computers: Object.entries(fam?.devices || {}).map(([id, d]) => { const s = parse(L.status?.[id]) || {}; return { id, name: d.name, user: s.User || '', net: s.Network || null, problem: s.SiteProblem || '', images: s.ImageProblem || '', at: s.At ? Date.parse(s.At) : 0, online: !!s.At && now - Date.parse(s.At) < 150000 }; }),
    parents: Object.entries(fam?.parents || {}).map(([id, p]) => ({ id, email: p.email })),
  };
}

export const emptyPolicy = () => ({ Id: newId(), DisplayName: '', Role: 'Child', Enabled: true, Theme: 'clean', Hours: {}, DailyMinutes: {}, WeeklyMinutes: null, InternetEnabled: true, Sites: 'Off', BlockedTopics: [], BlockedSites: [], AllowedSites: [], Tasks: [], SafeSearch: true, SafeYoutube: true, Images: 'Off', Apps: [], HomeworkMode: false, HomeworkApps: [], HomeworkNoInternet: false, HomeworkCounts: true, ShabbatBefore: null, ShabbatAfter: null, HolidaysLikeShabbat: true, TimeUp: 'Lock', TimeUpNoInternet: true, TimeUpApps: 'All', TimeUpList: [] });
export const grant = (UserId, minutes, Kind = 'Time', Value = '') => ({ Id: newId(), UserId, Kind, Value, Until: new Date(Date.now() + minutes * 60000).toISOString() });
/** אישור משימה ← מה לכתוב בענן: הפרס נוסף, הבקשה נסגרת, ומשימה חד-פעמית נמחקת. */
export function reward(S, q) {
  const r = { Id: newId(), UserId: q.UserId, TaskId: q.Task, Text: q.Reason, Minutes: Math.min(1440, Math.max(1, q.Minutes)), Day: dayKey(new Date(q.At)), UsedDay: '' };
  const u = S.users.find((x) => x.Policy.Id === q.UserId), once = u?.Policy.Tasks?.some((t) => t.Id === q.Task && t.Once);
  return { [`rewards/${r.Id}`]: JSON.stringify(r), [`requests/${q.Id}`]: null, ...(once ? { [`users/${q.UserId}`]: JSON.stringify({ ...u, Policy: { ...u.Policy, Tasks: u.Policy.Tasks.filter((t) => t.Id !== q.Task) } }) } : {}) };
}
/** מפתחות של כל מה שכבר הוצג, כדי שההודעות באנדרואיד לא יחזרו עליו. אותו מבנה כמו ב-Inbox.java */
export function known(live) {
  const out = Object.entries(live?.requests || {}).map(([id, v]) => `r|${id}|${parse(v)?.At}`);
  for (const [dev, v] of Object.entries(live?.alerts || {})) for (const a of [].concat(parse(v) || [])) if (a) out.push(`a|${dev}|${a.At}|${a.Text}`);
  return out;
}
export const override = (UserId, minutes) => ({ UserId, Until: new Date(Date.now() + minutes * 60000).toISOString() });

/** תקופות לדוח, בימים. אותן תקופות ואותו חישוב כמו ב-src/Core/Report.cs */
export const PERIODS = { 1: 'היום', 7: '7 ימים', 28: '4 שבועות', 56: '8 שבועות' };
/** כמה ימים צריך לטעון, כולל ההשוואה לתקופה שלפני. */
export const needDays = (days) => days === 1 ? 8 : days === 56 ? 56 : days * 2;
/** היסטוריה מהענן ← סיכום לילד אחד. */
export function report(history, userId, days, now = new Date()) {
  const keys = daysBack(needDays(days), now), all = keys.map((d) => Object.values(history?.[d]?.[userId] || {}).map(parse).filter(Boolean));
  const mins = all.map((vs) => vs.reduce((s, v) => s + (v.Minutes || 0), 0)), sum = (a) => a.reduce((s, x) => s + x, 0), use = all.slice(0, days).flat();
  const prev = mins.slice(days).filter((m) => m > 0), add = (k) => { const r = {}; for (const v of use) for (const [n, m] of Object.entries(v[k] || {})) r[n] = (r[n] || 0) + m; return Object.entries(r).sort((a, b) => b[1] - a[1]); };
  const at = (n) => new Date(now.getFullYear(), now.getMonth(), now.getDate() - n), bars = [];
  if (days === 7) for (let i = 6; i >= 0; i--) bars.push({ label: 'אבגדהוש'[at(i).getDay()] + '׳', minutes: mins[i] });
  if (days > 7) for (let w = days / 7 - 1; w >= 0; w--) { const d = at(w * 7 + 6); bars.push({ label: `${d.getDate()}.${d.getMonth() + 1}`, minutes: sum(mins.slice(w * 7, w * 7 + 7)) }); }
  return { total: sum(mins.slice(0, days)), before: !prev.length ? null : days === 1 ? sum(prev) / prev.length : sum(prev), active: mins.slice(0, days).filter((m) => m > 0).length, bars,
    homework: sum(use.map((v) => v.Homework || 0)), hidden: sum(use.map((v) => v.Images || 0)), apps: add('Apps'), sites: add('Sites').map(([s]) => s), blocked: Object.entries(Object.assign({}, ...use.map((v) => v.Blocked))) };
}
export function compare(now, before, days) {
  if (before === null) return null;
  const what = days === 1 ? 'מהממוצע ליום בשבוע שלפני' : days === 7 ? 'מ-7 הימים שלפני' : 'מ-4 השבועות שלפני';
  return Math.abs(now - before) < 1 ? 'בערך כמו קודם' : `${dur(Math.abs(now - before))} ${now > before ? 'יותר' : 'פחות'} ${what}`;
}
