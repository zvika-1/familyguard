// מדפיס דוגמאות למה שהטלפון כותב, לבדיקה ש-C# קורא אותן
import { writeFileSync } from 'node:fs';
import * as M from '../src/model.js';
const Policy = { ...M.emptyPolicy(), Id: 'dan', DisplayName: 'דן', Hours: { 0: M.parseHours('15:00-24:00'), 6: [] }, DailyMinutes: { 0: 45 }, Apps: [{ Exe: M.exe('Game'), DailyMinutes: null }], TimeUp: 'Limit', TimeUpApps: 'Only', TimeUpList: ['word.exe'], ShabbatBefore: 30, HomeworkCounts: false, Sites: 'Only', BlockedTopics: ['games'], AllowedSites: M.sites('https://www.Wikipedia.org/x example.co.il'), SafeYoutube: false, Images: 'Strict', Tasks: [{ Id: 't1', Name: 'כלים', Minutes: 20, Once: true }] };
// לוח החגים של הטלפון ל-10 שנים, להשוואה
if (process.argv[2] === 'days') { console.log(Array.from({ length: 3653 }, (_, i) => M.dayIndex({}, new Date(2026, 0, 1 + i, 12))).join('')); process.exit(); }
if (process.argv[2] === 'shabbat') { writeFileSync(1, M.CITIES.map((c) => c.name + ':' + Array.from({ length: 366 }, (_, i) => { const d = new Date(2027, 0, 1 + i, 12); return `${M.entryUtc(d, c)}-${M.exitUtc(d, c)}`; }).join(',')).join('\n')); process.exit(); }
console.log(JSON.stringify(Object.fromEntries(Object.entries({
  'users/dan': { Policy, Hash: await M.hashPassword('סוד1234') },
  'grants/g2': { ...M.grant('dan', 30, 'Site', 'roblox.com'), Id: 'g2' },
  'grants/g1': { ...M.grant('dan', 30, 'App', 'game.exe'), Id: 'g1' },
  'rewards/w1': { ...JSON.parse(Object.values(M.reward({ users: [] }, { Id: 'q', UserId: 'dan', Task: 't1', Reason: 'כלים', Minutes: 20, At: '2026-12-23T10:00:00Z' }))[0]), Id: 'w1' },
  'overrides/lock/*': M.override('*', 60), 'overrides/pause/dan': M.override('dan', 60),
  settings: { WarnMinutes: [10, 2], SignOutOnAway: false, City: 'חיפה', Networks: [{ Id: 'n1', Name: 'הבית', Provider: 'netfree', FilterToo: true }] },
}).map(([k, v]) => [k, JSON.stringify(v)]))));
