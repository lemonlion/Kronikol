// A bare page: details elements the browser may skip, drawn open, scrolled away and closed there. How tall are they once back on the screen, and is their title there?
// node bare-close.js [--w27 <package>]    Each candidate is a rule tried on a page of its own.
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
if (args.w27) process.env.PLAYWRIGHT_BROWSERS_PATH = args.browsers || path.join(__dirname, '..', 'browsers');
const pw = require(args.w27 ? args.w27 : require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const RULES = {
  'as it is': '',
  'laid out while closed': '.s:not([open]) { content-visibility: visible }',
  'no auto': '.s:not([open]) { contain-intrinsic-size: 20px }',
  'contents display none': '.s:not([open]) > :not(summary) { display: none }',
  'contents touched': '.s:not([open]) > :not(summary) { margin-top: 1px }',
  'title touched': '.s:not([open]) > summary { padding-bottom: 1px }',
  'card a flex box': '.s:not([open]) { display: flex; flex-direction: column }',
  'card a flow root': '.s:not([open]) { display: flow-root }',
  'laid out + card a flex box': '.s:not([open]) { content-visibility: visible; display: flex; flex-direction: column }',
  'card inline-block then block': '.s:not([open]) { display: grid }',
  'laid out + title touched': '.s:not([open]) { content-visibility: visible } .s:not([open]) > summary { padding-bottom: 1px }',
  'laid out + contents touched': '.s:not([open]) { content-visibility: visible } .s:not([open]) > :not(summary) { margin-top: 1px }',
  'laid out + contents none': '.s:not([open]) { content-visibility: visible } .s:not([open]) > :not(summary) { display: none }',
};
(async () => {
  const browser = await pw[args.engine || 'webkit'].launch({ headless: true });
  const one = async ([name, css], outer) => {
    const p = await (await browser.newContext({ viewport: { width: 800, height: 600 } })).newPage();
    await p.setContent(`<!DOCTYPE html><style>body{margin:0} .s{content-visibility:auto;contain-intrinsic-size:auto 150px;padding:10px;border-bottom:1px solid} .s>div{height:200px;background:#def} ${css}</style>`
      + Array.from({ length: 5 }, (_, f) => `<details class="f" open><summary>Feature ${f}</summary>` + Array.from({ length: 5 }, (_, i) => `<details class="s" open><summary>Title ${f}.${i}</summary><div>contents</div></details>`).join('') + '</details>').join(''));
    const got = await p.evaluate(async outer => {
      const frame = () => new Promise(r => requestAnimationFrame(() => setTimeout(r))), root = document.documentElement;
      for (let i = 0; i < 200 && scrollY + innerHeight < root.scrollHeight - 2; i++) { scrollBy(0, 500); await frame(); await frame(); }
      scrollTo(0, 0); for (let i = 0; i < 6; i++) await frame();
      const fs = [...document.querySelectorAll('.f')], ss = [...document.querySelectorAll('.s')];
      if (outer) { fs.forEach(f => f.removeAttribute('open')); await frame(); await frame(); }
      ss.forEach(s => s.removeAttribute('open')); await frame(); await frame();
      if (outer) { fs.forEach(f => f.setAttribute('open', '')); await frame(); await frame(); }
      const page = root.scrollHeight, seen = [];
      for (const s of ss.filter((_, i) => i % 6 === 5)) {
        s.scrollIntoView({ block: 'center' }); for (let i = 0; i < 5; i++) await frame();
        const r = s.getBoundingClientRect(), hit = document.elementFromPoint(20, r.top + 18); seen.push([Math.round(r.height), !!(hit && hit.closest('summary') && hit.closest('.s') === s)]);
      }
      return { page, seen };
    }, outer);
    await p.close();
    return `page ${String(got.page).padStart(6)}  heights ${[...new Set(got.seen.map(s => s[0]))].join('/').padEnd(14)} titles there ${got.seen.filter(s => s[1]).length} of ${got.seen.length}`;
  };
  const want = args.rules ? args.rules.split(',').map(Number) : Object.keys(RULES).map((_, i) => i);
  for (const r of Object.entries(RULES).filter((_, i) => want.includes(i))) { const [a, b] = await Promise.all([one(r, false), one(r, true)]); console.log((args.w27 ? '27.2 ' : '') + r[0].padEnd(28), '| closed:', a, '| outer closed first:', b); }
  await browser.close();
})().catch(e => { console.error(String(e).slice(0, 400)); process.exit(1); });
