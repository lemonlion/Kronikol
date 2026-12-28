// Pages of my own, made from the given ones: the page frame decoded, its markup changed, and put back as a gzip frame (which the loader reads)
const fs = require('fs'), zlib = require('zlib'), path = require('path');
const R = process.env.KRONIKOL_235 + '/review-r2';
function remake(srcDir, src, dstDir, dst, change) {
  const html = fs.readFileSync(path.join(R, srcDir, src + '.html'), 'utf8');
  const re = /(<script id="kron-frame-page"[^>]*data-codec=")([a-z]+)("[^>]*data-length=")(\d+)("[^>]*>)([^<]*)(<\/script>)/;
  const m = re.exec(html), buf = Buffer.from(m[6], 'base64');
  const page = (m[2] === 'zstd' ? zlib.zstdDecompressSync(buf) : zlib.gunzipSync(buf)).toString('utf8');
  const out = Buffer.from(change(page), 'utf8');
  const made = html.replace(re, () => m[1] + 'gzip' + m[3] + out.length + m[5] + zlib.gzipSync(out).toString('base64') + m[7]);
  fs.mkdirSync(path.join(R, dstDir), { recursive: true });
  fs.writeFileSync(path.join(R, dstDir, dst + '.html'), made);
  console.log(dstDir + '/' + dst, made.length);
}
// every scenario's diagram box followed by n more, drawn from other scenarios' sources
function more(n, total) {
  return page => {
    const data = {};
    const at = page.lastIndexOf('<script id="puml-data"'), open = page.indexOf('>', at) + 1, end = page.indexOf('</script>', open);
    const all = JSON.parse(page.slice(open, end));
    let head = page.slice(0, open), tail = page.slice(end);
    const cut = head.lastIndexOf('id="report-content"');
    let body = head.slice(cut), k = 0;
    body = body.replace(/<div class="plantuml-browser" id="(puml-\d+)" data-diagram-type="plantuml"><\/div>/g, (whole, id) => {
      let s = whole;
      for (let i = 1; i <= n; i++) {
        const nid = id + '0' + i, from = 'puml-' + ((Number(id.slice(5)) + i * 3) % total);
        all[nid] = all[from];
        s += whole.replace(id, nid);
      }
      k++;
      return s;
    });
    return head.slice(0, cut) + body + JSON.stringify(all).replace(/</g, '\\u003c') + tail;
  };
}
module.exports = { remake, more, R };
if (require.main === module) {
  for (const [from, to] of [['pages', 'work/px'], ['pages-before', 'work/px-before']]) {
    remake(from, 'diagrams', to, 'multi', more(2, 24));
    for (const f of ['before', 'other']) fs.copyFileSync(path.join(R, from, f + '.html'), path.join(R, to, f + '.html'));
  }
}
// the same page with no compression: its frame's html as the file, each diagram's source gzipped into the page's data, as a plain report has them
function plain(srcDir, src, dstDir, dst, change) {
  const html = fs.readFileSync(path.join(R, srcDir, src + '.html'), 'utf8');
  const m = /<script id="kron-frame-page"[^>]*data-codec="([a-z]+)"[^>]*>([^<]*)<\/script>/.exec(html);
  const dec = (c, b) => c === 'zstd' ? zlib.zstdDecompressSync(b) : c === 'gzip' ? zlib.gunzipSync(b) : b;
  let page = dec(m[1], Buffer.from(m[2], 'base64')).toString('utf8');
  const pieces = [...html.matchAll(/<script id="kron-frame-diagrams-\d+"[^>]*data-codec="([a-z]+)"[^>]*>([^<]*)<\/script>/g)].map(x => dec(x[1], Buffer.from(x[2], 'base64')));
  const index = JSON.parse(/<script id="kron-diagram-index"[^>]*>([^<]*)<\/script>/.exec(html)[1]);
  const sources = [];
  index.forEach((lengths, p) => { let at = 0; lengths.forEach(n => { sources.push(pieces[p].subarray(at, at + n)); at += n; }); });
  if (change) page = change(page);
  // every json payload of the page: a token (U+0001 and a number) is the diagram's source, gzip and base64
  page = page.replace(/"\\u0001(\d+)"/g, (w, n) => JSON.stringify(zlib.gzipSync(sources[+n]).toString('base64')));
  fs.mkdirSync(path.join(R, dstDir), { recursive: true });
  fs.writeFileSync(path.join(R, dstDir, dst + '.html'), page);
  console.log(dstDir + '/' + dst, page.length);
}
module.exports.plain = plain;
