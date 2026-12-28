// Writes a copy of a compressed report with its inner page changed: node variant.js in.html out.html variant[,variant]
// The page frame is decoded, each replacement is made exactly once (a text not found once is an error), and it is
// compressed again, so the loader, the diagram pieces and the timing of opening stay as the report has them.
const fs = require('fs'), zlib = require('zlib'), path = require('path');
const variants = require('./variants.js');
const [, , input, output, names] = process.argv;
let html = fs.readFileSync(path.resolve(__dirname, input), 'utf8');
const m = html.match(/<script id="kron-frame-page"[^>]*data-length="(\d+)"[^>]*>([^<]*)<\/script>/);
let page = zlib.zstdDecompressSync(Buffer.from(m[2].trim(), 'base64')).toString('utf8');
for (const name of (names || '').split(',').filter(Boolean)) {
  if (!variants[name]) throw new Error('no variant ' + name);
  for (const [from, to] of variants[name]) {
    const n = page.split(from).length - 1;
    if (n !== 1) throw new Error(`${name}: found ${n} times: ${from.slice(0, 90)}`);
    page = page.replace(from, () => to);
  }
}
const bytes = Buffer.from(page, 'utf8');
const packed = zlib.zstdCompressSync(bytes, { params: { [zlib.constants.ZSTD_c_compressionLevel]: 6 } }).toString('base64');
html = html.replace(m[0], () => m[0].replace(/data-length="\d+"/, `data-length="${bytes.length}"`).replace(m[2], () => packed));
fs.writeFileSync(path.resolve(__dirname, output), html);
if (process.env.PLAIN) fs.writeFileSync(path.resolve(__dirname, process.env.PLAIN), page);
console.log(output, names || '(unchanged)', bytes.length);
