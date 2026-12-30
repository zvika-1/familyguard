import test from 'node:test';
import assert from 'node:assert/strict';
import * as M from '../src/model.js';

test('שעות', () => {
  assert.deepEqual(M.parseHours('8-10, 15:30-00:00'), [{ Start: 480, End: 600 }, { Start: 930, End: 1440 }]);
  assert.equal(M.formatHours(M.parseHours('8-10,15:30-24:00')), '08:00-10:00, 15:30-24:00');
  assert.deepEqual(M.parseHours(''), []);
  for (const bad of ['abc', '10-8', '25-26', '8:70-9']) assert.throws(() => M.parseHours(bad));
});
test('מספרים, קודים ותוכנות', () => {
  assert.equal(M.number('', 'x'), null); assert.equal(M.number('0', 'x'), 0); assert.throws(() => M.number('-5', 'x')); assert.throws(() => M.number('2000', 'x', 1440));
  assert.match(M.newCode(), /^[A-Z2-9]{8}$/); assert.equal(M.cleanCode('ab-cd 23'), 'ABCD23'); assert.equal(M.exe(' Game '), 'game.exe');
  assert.deepEqual(M.daysBack(3, new Date(2026, 2, 1)), ['2026-03-01', '2026-02-28', '2026-02-27']);
});
test('קריאה מהענן: זמנים מכל המחשבים, מה שפג לא מוצג, ומידע פגום לא מפיל', () => {
  const now = Date.now(), s = (v) => JSON.stringify(v), at = (m) => new Date(now + m * 60000).toISOString();
  const S = M.read({ name: 'כהן', devices: { d1: { name: 'סלון' }, d2: { name: 'חדר' } }, live: {
    users: { a: s({ Policy: { Id: 'a', DisplayName: 'דן' } }), b: 'garbage' }, grants: { x: s(M.grant('a', 5)), y: s({ Id: 'y', Until: at(-1) }) },
    overrides: { lock: { '*': s({ UserId: '*', Until: at(9) }), a: s({ UserId: 'a', Until: at(-9) }) } },
    usage: { '2026-01-01': { a: { d1: s({ Minutes: 10 }), d2: s({ Minutes: 5 }) } } }, status: { d1: s({ At: at(-1), User: 'דן' }), d2: s({ At: at(-10), User: '' }) } } }, now);
  assert.equal(S.users.length, 1); assert.equal(S.grants.length, 1); assert.deepEqual(Object.keys(S.lock), ['*']); assert.equal(S.usage.a['2026-01-01'], 15);
  assert.deepEqual(S.computers.map((c) => c.online), [true, false]);
  assert.equal(M.read(null).users.length, 0);
});
test('חגים וגרסאות', () => {
  const D = (s) => M.dayIndex({}, new Date(s + 'T23:30')), at = { '2026-09-11': 5, '2026-09-13': 6, '2026-09-20': 5, '2026-09-21': 6, '2026-09-27': 0, '2027-04-21': 5, '2027-04-22': 6, '2027-06-11': 6, '2026-04-02': 6, '2026-12-22': 2 };
  for (const [d, i] of Object.entries(at)) assert.equal(D(d), i, d);
  assert.equal(M.dayIndex({ HolidaysLikeShabbat: false }, new Date('2027-04-22T12:00')), 4);
  assert.ok(M.newer('0.10.0', '0.9.9')); assert.ok(!M.newer('0.4.0', '0.4.0')); assert.ok(!M.newer('0.4.0', '1.0.0'));
});
test('דוח', () => {
  const r = M.report({ d1: { a: { p: '{"Minutes":10,"Apps":{"x.exe":3}}', q: '{"Minutes":5,"Apps":{"x.exe":4,"y.exe":9}}' } } }, 'a', ['d1', 'd2']);
  assert.equal(r.total, 15); assert.deepEqual(r.apps, [['y.exe', 9], ['x.exe', 7]]);
});
test('זמני שבת', () => {
  assert.match(M.coming('ירושלים', new Date(2026, 11, 23)), /כניסה 1[56]:\d\d, יציאה 17:\d\d/); assert.equal(M.city('לא קיים').name, 'ירושלים');
  assert.match(M.coming('תל אביב', new Date(2027, 5, 20)), /כניסה 19:[23]\d, יציאה 20:3\d/);
});
test('אתרים', () => {
  assert.deepEqual(M.sites('https://www.Example.com/a?b\n x.co.il, x.co.il'), ['example.com', 'x.co.il']); assert.throws(() => M.sites('hello'), /hello/); assert.equal(M.site('1.2.3.4'), null); assert.deepEqual(M.sites(' '), []);
  const r = M.report({ d1: { a: { p: '{"Minutes":1,"Sites":{"x.com":1,"y.com":2},"Blocked":{"z.com":"משחקים"}}', q: '{"Minutes":1,"Sites":{"x.com":5}}' } } }, 'a', ['d1']);
  assert.deepEqual(r.sites, ['x.com', 'y.com']); assert.deepEqual(r.blocked, [['z.com', 'משחקים']]);
});
