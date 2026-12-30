// בונה את רשימות האתרים הגדולות (sites.bin) ממאגרים חופשיים, בגרסה קבועה. שמות האתרים נשמרים כגיבוב קצר בלבד.
// מבנה: FGL1, ואז לכל נושא: אורך השם (בית), שם, כמות (4 בתים), וגיבובים ממוינים של 5 בתים.
import { createHash } from 'node:crypto';
import { writeFileSync, mkdirSync } from 'node:fs';
const B = 'https://raw.githubusercontent.com/blocklistproject/Lists/ee3bdbaddf49c756cf3340bb2e6a9dee5282d1c6/alt-version/';     // Unlicense
const H = 'https://raw.githubusercontent.com/StevenBlack/hosts/0097ddebeced34b7fbd7bebf014116606ad800b8/alternates/';             // MIT
const TOPICS = { adult: [B + 'porn-nl.txt', H + 'porn-only/hosts'], gambling: [B + 'gambling-nl.txt', H + 'gambling-only/hosts'], drugs: [B + 'drugs-nl.txt'], piracy: [B + 'piracy-nl.txt', B + 'torrent-nl.txt'] };
// אתרים כלליים שנכנסו לרשימות בטעות
const NOT = new Set(`archive.org nasa.gov gutenberg.org pbs.org freewebs.com hwcdn.net x1cdn.com postimage.org cafepress.com kinopoisk.ru pbteen.com nwsource.com vs.com suggest.com nicovideo.jp hearstmags.com rxlist.com drugs.com
  asacp.org rtalabel.org opensharing.org solidoak.com sportingnews.com deadspin.com pogo.com extreme-dm.com extremetracking.com hotwords.com palcomp3.com 51.la localhost.localdomain`.split(/\s+/));
// מוסדות ממשלה וחינוך: ברשימות הם מופיעים בטעות או בגלל פריצה ישנה
const OFFICIAL = /\.(gov|edu|mil)(\.[a-z]{2})?$|\.ac\.[a-z]{2}$|\.k12\.[a-z]{2}$/;
const parts = [Buffer.from('FGL1')];
for (const [topic, urls] of Object.entries(TOPICS)) {
  const all = new Set();
  for (const u of urls) {
    const r = await fetch(u); if (!r.ok) throw new Error(`${r.status} ${u}`);
    for (let l of (await r.text()).split('\n')) {
      l = l.replace(/#.*/, '').trim().toLowerCase().replace(/^(0\.0\.0\.0|127\.0\.0\.1)\s+/, '').replace(/^www\./, '');
      if (/^[a-z0-9_-]+(\.[a-z0-9_-]+)+$/.test(l) && !/^[\d.]+$/.test(l) && !NOT.has(l) && !OFFICIAL.test(l)) all.add(l);
    }
  }
  // אתר שההורה שלו כבר ברשימה מיותר, כי הבדיקה כוללת את כל תתי האתרים
  const keep = [...all].filter((d) => { for (let i = d.indexOf('.'); i > 0; i = d.indexOf('.', i + 1)) if (all.has(d.slice(i + 1))) return false; return true; });
  if (keep.length < 1000) throw new Error(`${topic}: רק ${keep.length} אתרים`);
  const hashes = [...new Set(keep.map((d) => createHash('sha256').update(d).digest('hex').slice(0, 10)))].sort();
  const n = Buffer.alloc(4); n.writeUInt32BE(hashes.length);
  parts.push(Buffer.from([topic.length]), Buffer.from(topic), n, Buffer.from(hashes.join(''), 'hex'));
  console.log(topic, all.size, '->', hashes.length);
}
const out = process.argv[2] || 'sites.bin'; writeFileSync(out, Buffer.concat(parts)); console.log(out);
