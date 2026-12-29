// swapall.js <from dir of sources> <to dir of sources> <out dir> page.html...   every script and style that differs, put into a report's compressed page
const fs = require('fs'), path = require('path'), zlib = require('zlib'); const [, , a, b, out, ...pages] = process.argv;
const norm = s => s.replace(/\r\n/g, '\n').trim(), read = (d, f) => norm(fs.readFileSync(path.join(d, f), 'utf8'));
const files = fs.readdirSync(b).filter(f => /\.(js|css)$/.test(f) && fs.existsSync(path.join(a, f)) && read(a, f) !== read(b, f));
fs.mkdirSync(out, { recursive: true });
for (const p of pages) {
  let html = fs.readFileSync(p, 'utf8'); const m = html.match(/<script id="kron-frame-page"[^>]*data-length="(\d+)"[^>]*>([^<]*)<\/script>/), said = [];
  if (!m) { console.log(path.basename(p), 'no compressed page'); continue; }
  let page = zlib.zstdDecompressSync(Buffer.from(m[2].trim(), 'base64')).toString('utf8');
  for (const f of files) {
    const from = read(a, f), n = page.split(from).length - 1, h = html.split(from).length - 1;
    if (n === 1) page = page.replace(from, () => read(b, f)); if (h === 1) html = html.replace(from, () => read(b, f));
    // (this one has a name filled in, so it is not in the page as it is in the sources)
    const was = "forEach(function(d) { d.removeAttribute('open'); });\n    _openedBySearch = [];", is = "forEach(function(d) { d.removeAttribute('open'); });\n    if (typeof closed_at_once === 'function') closed_at_once(_openedBySearch);\n    _openedBySearch = [];";
    if (n + h === 0 && f === 'report-search-function.js' && read(b, f).includes('closed_at_once') && page.split(was).length === 2) { page = page.replace(was, () => is); continue; }
    if (n + h !== 1) said.push(f + ' found ' + n + '+' + h);
  }
  const bytes = Buffer.from(page, 'utf8'), packed = zlib.zstdCompressSync(bytes, { params: { [zlib.constants.ZSTD_c_compressionLevel]: 6 } }).toString('base64');
  html = html.replace(m[0], () => m[0].replace(/data-length="\d+"/, `data-length="${bytes.length}"`).replace(m[2], () => packed));
  fs.writeFileSync(path.join(out, path.basename(p)), html); console.log(path.basename(p), files.length + ' files', said.join('; ') || 'all swapped');
}
