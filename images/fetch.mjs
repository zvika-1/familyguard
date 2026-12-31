// מוריד את מודל זיהוי התמונות בגרסה קבועה, ובודק שלא השתנה. שימוש: node images/fetch.mjs images/model.onnx
import { createHash } from 'node:crypto'; import { inflateRawSync } from 'node:zlib'; import { writeFileSync } from 'node:fs';
const URL_ = 'https://files.pythonhosted.org/packages/1c/ee/1aa02d44ba958cc77e16ff1e41a0aac5e721037db7bf62b9c9d124917f87/nudenet-3.4.2-py3-none-any.whl', SHA = 'c15d8273adad2d0a92f014cc69ab2d6c311a06777a55545f2c4eb46f51911f0f', NAME = 'nudenet/320n.onnx';
const r = await fetch(URL_); if (!r.ok) throw new Error('HTTP ' + r.status); const z = Buffer.from(await r.arrayBuffer());
let end = z.length - 22; while (end >= 0 && z.readUInt32LE(end) !== 0x06054b50) end--;
for (let at = z.readUInt32LE(end + 16), n = z.readUInt16LE(end + 10); n--;) {
  const method = z.readUInt16LE(at + 10), size = z.readUInt32LE(at + 20), len = z.readUInt16LE(at + 28), skip = z.readUInt16LE(at + 30) + z.readUInt16LE(at + 32), local = z.readUInt32LE(at + 42), name = z.toString('utf8', at + 46, at + 46 + len);
  if (name === NAME) {
    const from = local + 30 + z.readUInt16LE(local + 26) + z.readUInt16LE(local + 28), raw = z.subarray(from, from + size), out = method ? inflateRawSync(raw) : raw;
    if (createHash('sha256').update(out).digest('hex') !== SHA) throw new Error('המודל השתנה');
    writeFileSync(process.argv[2], out); console.log(process.argv[2], out.length); process.exit(0);
  }
  at += 46 + len + skip;
}
throw new Error('המודל לא נמצא בקובץ');
