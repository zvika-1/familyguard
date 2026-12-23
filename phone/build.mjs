// בונה את האפליקציה ל-dist: קובץ JS אחד, והגדרות Firebase מ-cloud/config.json
import { build } from 'esbuild';
import { cpSync, readFileSync, writeFileSync, rmSync } from 'node:fs';
rmSync('dist', { recursive: true, force: true });
cpSync('public', 'dist', { recursive: true });
const version = /<Version>(.+?)</.exec(readFileSync('../Directory.Build.props', 'utf8'))[1];
const { googleWebClientId, ...config } = JSON.parse(readFileSync('../cloud/config.json', 'utf8'));
await build({ entryPoints: ['src/app.js'], bundle: true, minify: true, format: 'esm', target: 'es2021', outfile: 'dist/app.js', define: { CONFIG: JSON.stringify(config), VERSION: JSON.stringify(version), GOOGLE: JSON.stringify(googleWebClientId) } });
// כל בנייה מקבלת מטמון חדש, כדי שהטלפון יקבל את הגרסה החדשה
writeFileSync('dist/sw.js', readFileSync('dist/sw.js', 'utf8').replace('BUILD', Date.now().toString(36)));
