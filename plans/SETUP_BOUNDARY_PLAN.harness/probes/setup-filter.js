// What the page's Setup filter takes out of a scenario's diagram: the report's own stripSetup, run on the source a report carries.
// usage: node setup-filter.js <repo root> <TestRunReport.json> <scenario name's start> [...]
const fs = require('fs'), path = require('path');
const [, , root, report, ...names] = process.argv;
const read = f => fs.readFileSync(path.join(root, 'src/Kronikol/Reports', f), 'utf8');
function block(text, start) {                      // the statement at `start`, through the brace that closes it
  const at = text.indexOf(start); if (at < 0) throw new Error('not found: ' + start);
  let depth = 0, i = text.indexOf('{', at), quote = null;
  for (; i < text.length; i++) {
    const c = text[i], two = text.substr(i, 2);
    if (quote) { if (c === '\\') i++; else if (c === quote) quote = null; continue; }
    if (two === '//') { i = text.indexOf('\n', i); continue; }
    if (c === '/' && /[=(,:;!&|?{}]\s*$|return\s*$/.test(text.slice(at, i).slice(-12))) {   // a regex literal
      let cls = false; for (i++; ; i++) { if (text[i] === '\\') i++; else if (text[i] === '[') cls = true; else if (text[i] === ']') cls = false; else if (text[i] === '/' && !cls) break; } continue; }
    if (c === "'" || c === '"' || c === '`') { quote = c; continue; }
    if (c === '{') depth++; else if (c === '}' && --depth === 0) break;
  }
  return text.slice(at, i + 1);
}
const scripts = ['plantuml-browser-render-script.js', 'collapsible-notes-script.js'].map(read);
const window = {};
// the render script's reading of a statement, which the filter uses: its one-line patterns and the six functions over them
const render = scripts[0], fns = ['isNoteStatement', 'opensNoteBlock', 'closesNoteBlock', 'isMessageStatement', 'isBlockOpener', 'isBlockEnd'];
const patterns = render.split('\n').filter(l => /^\s*var _\w*Rx\s*=.*;\s*(\/\/.*)?$/.test(l)).join('\n');
new Function('window', patterns + '\n' + fns.map(f => block(render, `function ${f}(`)).join('\n') + '\n' + block(render, 'window._diagramStatements') + ';')(window);
const strip = new Function('window', block(scripts[1], 'function stripSetup(') + '; return stripSetup;')(window);
const walk = n => Array.isArray(n) ? n.flatMap(walk) : n && typeof n === 'object' ? (n.steps && n.diagrams ? [n] : Object.values(n).flatMap(walk)) : [];
const arrows = t => t.split('\n').filter(l => /^\w+ -\[[^\]]*\]-?> \w+:/.test(l)).map(l => l.replace(/ -\[[^\]]*\](-?)> /, '$1> ').replace(/\[\[#\S+ |\]\]/g, ''));
for (const s of walk(JSON.parse(fs.readFileSync(report, 'utf8').replace(/^\uFEFF/, '')).features)) {
  if (!names.some(n => s.name.startsWith(n))) continue;
  const d = s.diagrams[0], source = typeof d === 'string' ? d : Object.values(d).find(v => typeof v === 'string' && v.includes('@startuml'));
  const kept = arrows(strip(source)), all = arrows(source);
  console.log(s.name); console.log('   drawn box: ' + (/^partition\b.*Setup\s*$/m.test(source) ? 'yes' : 'none'));
  console.log('   the filter takes out: ' + (all.slice(0, all.length - kept.length).join(' | ') || 'nothing'));
}
