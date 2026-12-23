// לוגיקה בלי מסך ובלי רשת. המבנה זהה למה שהמחשב שומר (src/Core/Models.cs)
export const DAYS = ['ראשון', 'שני', 'שלישי', 'רביעי', 'חמישי', 'שישי', 'שבת'];
export const KINDS = { Time: 'עוד זמן', App: 'תוכנה', Internet: 'אינטרנט' };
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
    settings: { WarnMinutes: [5, 1], SignOutOnAway: true, ...parse(L.settings) },
    requests: vals(L.requests).map(([, v]) => v).sort((a, b) => Date.parse(a.At) - Date.parse(b.At)),
    grants: vals(L.grants).map(([, v]) => v).filter(future),
    pause: over('pause'), lock: over('lock'), nonet: over('nonet'), usage,
    computers: Object.entries(fam?.devices || {}).map(([id, d]) => { const s = parse(L.status?.[id]) || {}; return { id, name: d.name, user: s.User || '', at: s.At ? Date.parse(s.At) : 0, online: !!s.At && now - Date.parse(s.At) < 150000 }; }),
    parents: Object.entries(fam?.parents || {}).map(([id, p]) => ({ id, email: p.email })),
  };
}

export const emptyPolicy = () => ({ Id: newId(), DisplayName: '', Role: 'Child', Enabled: true, Theme: 'clean', Hours: {}, DailyMinutes: {}, WeeklyMinutes: null, InternetEnabled: true, Apps: [], HomeworkMode: false, HomeworkApps: [], HolidaysLikeShabbat: true, TimeUp: 'Lock', TimeUpNoInternet: true, TimeUpApps: 'All', TimeUpList: [] });
export const exes = (s) => [...new Set(s.split(',').map(exe).filter(Boolean))];
export const grant = (UserId, minutes, Kind = 'Time', Value = '') => ({ Id: newId(), UserId, Kind, Value, Until: new Date(Date.now() + minutes * 60000).toISOString() });
export const override = (UserId, minutes) => ({ UserId, Until: new Date(Date.now() + minutes * 60000).toISOString() });

/** היסטוריה מהענן ← לכל ילד: דקות ליום, ותוכנות מהנפוצה ביותר. */
export function report(history, userId, days) {
  const perDay = days.map((d) => { let m = 0; for (const v of Object.values(history?.[d]?.[userId] || {})) m += parse(v)?.Minutes || 0; return { day: d, minutes: m }; });
  const apps = {};
  for (const d of days) for (const v of Object.values(history?.[d]?.[userId] || {})) for (const [a, m] of Object.entries(parse(v)?.Apps || {})) apps[a] = (apps[a] || 0) + m;
  return { perDay, total: perDay.reduce((s, x) => s + x.minutes, 0), apps: Object.entries(apps).sort((a, b) => b[1] - a[1]) };
}
