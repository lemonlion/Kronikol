// Writes copies of the plain bench page with the line-up code broken in the ways it could regress. Each text must occur once.
const fs = require('fs'), path = require('path');
const [src, outDir] = process.argv.slice(2);
const html = fs.readFileSync(src, 'utf8'), stem = path.basename(src, '.plain.html');
const M = {
  // the outline is drawn again on every toggle, its memo never hit
  'memo-off': [["outline = _lineUps.get(key);", "outline = null;"]],
  // every toggle draws its parts a second time: the check after drawing always asks for it
  'second-pass': [["return off > 1 ? lineUpFrom(", "return off > -1 ? lineUpFrom("]],
  // 5.7.0 to 5.7.2: the parts sized and placed only once shown, a frame later (the real one; 5.7.3 fixed it)
  'late-sizing': [["if (window._sizeHiddenParts) window._sizeHiddenParts(container, newEls, zoom);", ""]],
  // the row differs from one toggle to the next, so no part is ever in the cache
  'row-unstable': [["out.push((out.length ? '& ' : '') + names[i]", "if (!out.length) out.push(\"' \" + Math.random()); out.push((out.length > 1 ? '& ' : '') + names[i]"]],
  // each part's place read back from the layout after a write, part by part
  'layout-per-part': [["parts.forEach(function(p, k) { if (firsts[k] === null) delete p._kShift; else p._kShift = most - firsts[k]; });",
    "parts.forEach(function(p, k) { if (firsts[k] === null) delete p._kShift; else p._kShift = most - firsts[k]; p.style.display = ''; p.style.marginLeft = '1px'; p.offsetWidth; p.style.marginLeft = ''; p.style.display = 'none'; });"]],
  // the line-up's own script gets slow: 100 ms more on every toggle
  'slow-100ms': [["var key = fragments.join('\\u0000'),", "for (var _t = performance.now(); performance.now() - _t < 100;); var key = fragments.join('\\u0000'),"]],
};
for (const [name, edits] of Object.entries(M)) {
  let h = html;
  for (const [a, b] of edits) { const n = h.split(a).length - 1; if (n !== 1) { console.log(`${name}: found ${n} times: ${a.slice(0, 70)}`); process.exitCode = 1; } h = h.replace(a, () => b); }
  fs.writeFileSync(path.join(outDir, `${stem}-${name}.html`), h);
}
console.log('wrote', Object.keys(M).join(', '));
