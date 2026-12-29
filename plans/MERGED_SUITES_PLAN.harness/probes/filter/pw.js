// PLAYWRIGHT: the folder of a playwright-core with its Chromium; W: the folder the worlds are in
const { chromium } = require(process.env.PLAYWRIGHT);
const R = process.env.W.replace(/\\/g, '/').replace(/\/?$/, '/');
let browser = null;
exports.R = R;
exports.open = async (html, o = {}) => {
  browser = browser || chromium.launch(); const its = await browser;
  const ctx = await its.newContext({ viewport: { width: o.width || 1400, height: o.height || 900 }, colorScheme: o.dark ? 'dark' : 'light', acceptDownloads: true, hasTouch: !!o.touch });
  const page = await ctx.newPage(); page.errors = [];
  page.on('pageerror', e => page.errors.push(String(e)));
  page.on('console', m => { if (m.type() === 'error') page.errors.push('console: ' + m.text()); });
  await page.goto('file:///' + (/^[A-Z]:/.test(html) ? html : R + html) + (o.hash || ''));
  await page.waitForSelector('details.feature', { state: 'attached', timeout: 60000 });
  await page.waitForTimeout(o.wait || 500);
  return page;
};
exports.close = async () => { if (browser) await (await browser).close(); browser = null; };
exports.filters = async p => { if (await p.evaluate(() => document.getElementById('filtering-box').hidden)) { await p.locator('.nav-filters-toggle').click(); await p.waitForTimeout(250); } };
exports.shown = p => p.evaluate(() => Array.from(document.querySelectorAll('details.feature')).filter(f => f.style.display !== 'none')
  .flatMap(f => Array.from(f.querySelectorAll('details.scenario')).filter(s => s.style.display !== 'none').map(s => '[' + f.getAttribute('data-suite') + '] ' + f.querySelector('summary').firstChild.nodeValue.trim() + ' / ' + s.id)));
exports.bySuite = async p => { const out = {}; for (const s of await exports.shown(p)) { const k = s.slice(0, s.indexOf(']') + 1); out[k] = (out[k] || 0) + 1; } return out; };
exports.chips = p => p.evaluate(() => Array.from(document.querySelectorAll('.suite-toggle')).map(c => ({ v: c.getAttribute('data-suite'), none: c.hasAttribute('data-none'), n: +c.getAttribute('data-scenarios'), text: c.textContent, pressed: c.getAttribute('aria-pressed') })));
exports.readout = p => p.evaluate(() => document.querySelector('.filter-readout').textContent);
exports.hash = p => p.evaluate(() => location.hash);
exports.bar = async (p, text) => { await p.evaluate(t => { const b = document.getElementById('searchbar'); b.value = t; b.dispatchEvent(new Event('input', { bubbles: true })); }, text); await p.waitForTimeout(700); };
exports.search = async (p, q) => { await p.evaluate(q => window.kronikol_search.run(q), q); await p.waitForTimeout(700); };
exports.side = p => p.evaluate(() => { const out = {}; let h = ''; document.querySelectorAll('#panel-search .search-side-heading, #panel-search .search-side-row').forEach(e => { if (e.classList.contains('search-side-heading')) { h = e.textContent; out[h] = []; } else out[h].push((e.querySelector('.search-side-name') || {}).textContent + ' = ' + ((e.querySelector('.search-side-count, .search-side-pill') || {}).textContent || '') + (e.classList.contains('is-current') ? ' *' : '') + (e.querySelector('.search-side-exclude') ? ' x' : '')); }); return out; });
exports.results = p => p.evaluate(() => ({ count: (document.querySelector('#panel-search .search-count') || {}).textContent, tab: document.querySelector('.report-tab[data-tab="search"]') ? document.querySelector('.report-tab[data-tab="search"]').textContent : null, q: search_query(), n: fc().items.filter(i => !i.xq && !i.xs).length, by: fc().items.filter(i => !i.xq && !i.xs).reduce((a, i) => { const s = '[' + i.f.getAttribute('data-suite') + ']'; a[s] = (a[s] || 0) + 1; return a; }, {}) }));
