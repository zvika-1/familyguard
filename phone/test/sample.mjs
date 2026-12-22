// מדפיס דוגמאות למה שהטלפון כותב, לבדיקה ש-C# קורא אותן
import * as M from '../src/model.js';
const Policy = { ...M.emptyPolicy(), Id: 'dan', DisplayName: 'דן', Hours: { 0: M.parseHours('15:00-24:00'), 6: [] }, DailyMinutes: { 0: 45 }, Apps: [{ Exe: M.exe('Game'), DailyMinutes: null }] };
console.log(JSON.stringify(Object.fromEntries(Object.entries({
  'users/dan': { Policy, Hash: await M.hashPassword('סוד1234') },
  'grants/g1': { ...M.grant('dan', 30, 'App', 'game.exe'), Id: 'g1' },
  'overrides/lock/*': M.override('*', 60), 'overrides/pause/dan': M.override('dan', 60),
  settings: { WarnMinutes: [10, 2], SignOutOnAway: false },
}).map(([k, v]) => [k, JSON.stringify(v)]))));
