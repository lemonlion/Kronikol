// R16's own steps in one engine, traced frame by frame.
// node r16.js --engine webkit --page report.html --workers 4 --seconds 50 --out out/x.json [--burn 0]
const path = require('path'), fs = require('fs');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const engine = args.engine || 'webkit', workers = +(args.workers || 1), seconds = +(args.seconds || 50);
const pkg = args.pkg || require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package';
const pw = require(pkg);
const dir = path.join(__dirname, 'pages');
const url = 'file:///' + path.join(dir, args.page || 'report.html').replace(/\\/g, '/');
const before = 'file:///' + path.join(dir, 'before.html').replace(/\\/g, '/');

// what the page records about itself: every frame's scroll, the scenario's top, the heights of the cards near it
const tracer = () => {
  const T = window.__T = { ev: [], fr: [], on: false };
  const t0 = performance.now();
  const now = () => Math.round((performance.now() - t0) * 10) / 10;
  T.now = now;
  const wrap = (name) => {
    const real = History.prototype[name];
    History.prototype[name] = function (s, t, u) {
      try { const k = s && s.kronikol; T.ev.push([now(), name, k ? JSON.stringify({ id: k.id, kind: k.kind, scroll: k.scroll }) : null, String(u || '').replace(/^.*#/, '#').slice(0, 60), T.near ? T.near() : '']); } catch (e) { }
      return real.apply(this, arguments);
    };
  };
  wrap('pushState'); wrap('replaceState');
  const realTo = window.scrollTo;
  window.scrollTo = function (a, b) { const y0 = scrollY; const r = realTo.apply(this, arguments); T.ev.push([now(), 'scrollTo', typeof a === 'object' ? a.top : b, 'from ' + y0 + ' to ' + scrollY]); return r; };
  const realInto = Element.prototype.scrollIntoView;
  Element.prototype.scrollIntoView = function () { const y0 = scrollY; const r = realInto.apply(this, arguments); T.ev.push([now(), 'scrollIntoView', (this.id || this.className || this.tagName) + '', 'from ' + y0 + ' to ' + scrollY]); return r; };
  T.snap = () => {
    const c = T.cards; if (!c) return null;
    return { t: now(), y: scrollY, top: T.sc.getBoundingClientRect().top, h: c.map(e => Math.round(e.getBoundingClientRect().height * 2) / 2).join(' ') };
  };
  T.arm = (sid) => {
    T.sc = document.querySelector(`details.scenario[data-stable-id='${sid}']`);
    const all = [...document.querySelectorAll('details.scenario')], i = all.indexOf(T.sc);
    T.base = i; T.all = all; T.cards = all.slice(Math.max(0, i - 6), i + 6);
    if (T.on) return; T.on = true;
    addEventListener('popstate', e => { const k = e.state && e.state.kronikol; T.ev.push([now(), 'popstate', k ? JSON.stringify({ id: k.id, scroll: k.scroll }) : null]); }, true);
    addEventListener('scroll', () => T.ev.push([now(), 'scroll', scrollY]), true);
    const name = T.all.map(e => (e.querySelector('summary').textContent.match(/\d+\.\d/) || ['?'])[0]);
    let hs = T.all.map(e => e.getBoundingClientRect().height);
    T.diff = () => {
      const d = [], now2 = T.all.map(e => e.getBoundingClientRect().height);
      now2.forEach((h, i) => { if (Math.abs(h - hs[i]) > 0.6) d.push(name[i] + ':' + hs[i] + '>' + h); });
      hs = now2; if (d.length) T.ev.push([now(), 'cards', d.join(' '), 'y ' + scrollY + ' top ' + T.sc.getBoundingClientRect().top]);
    };
    T.tall = () => T.all.map((e, i) => [name[i], e.getBoundingClientRect().height]).filter(x => x[1] > 170).map(x => x[0]).join(' ');
    // which card is drawn or skipped, as the engine says it: no box is read, so nothing is laid out for it
    document.addEventListener('contentvisibilityautostatechange', e => {
      const i = T.all.indexOf(e.target); T.ev.push([now(), 'cv', (i < 0 ? e.target.className : name[i]) + (e.skipped ? ' skipped' : ' drawn')]); }, true);
    // the heights the note was taken in: capture() has just laid the page out, so reading them again changes nothing
    T.near = () => T.cards.map((e, i) => name[Math.max(0, T.base - 6) + i] + ':' + Math.round(e.getBoundingClientRect().height * 2) / 2).join(' ');
    let last = null;
    if (!window.__REC) return;
    (function tick() {
      T.diff();
      const s = T.snap(), key = s.y + '|' + s.top + '|' + s.h;
      if (key !== last) { T.fr.push([s.t, s.y, s.top, s.h]); last = key; if (T.fr.length > 4000) T.fr.shift(); }
      requestAnimationFrame(tick);
    })();
  };
  // the position the page would save now, worked out the way capture() does, and where a saved one stands
  T.place = () => {
    const bar = document.querySelector('.toolbar-row.report-nav'), line = bar.getBoundingClientRect().height + (parseFloat(getComputedStyle(bar).top) || 0);
    const under = document.elementsFromPoint(innerWidth / 2, line + 2).find(e => e.closest('details.scenario, details.feature') && !e.closest('.report-nav'));
    const d = under && under.closest('details.scenario') || under && under.closest('details.feature');
    return { line, at: d ? d.querySelector('summary').textContent.trim().slice(0, 40) : null, dy: d ? d.getBoundingClientRect().top - line : null };
  };
};

const N = 'n => !window.kronikol_nav || parseInt(document.documentElement.getAttribute("data-kron-nav") || "0", 10) > n';
const count = p => p.evaluate('() => parseInt(document.documentElement.getAttribute("data-kron-nav") || "0", 10)'.replace('() => ', ''));
const settled = (p, n) => p.waitForFunction(`(${N})(${n})`, null, { polling: 200, timeout: 60000 });
const twoFrames = p => p.evaluate(() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r))));
async function open(p, hash) {
  await p.goto(before); await p.goto(url + (hash || ''));
  await p.locator('details.feature').first().waitFor({ state: 'attached' });
  await settled(p, 0);
}
async function inViewAndStill(p, el) {
  await el.evaluate(el => { window.__heldStill = el; window.__heldSince = null; });
  await p.waitForFunction(() => {
    const el = window.__heldStill, bar = document.querySelector('.toolbar-row.report-nav');
    const r = el.getBoundingClientRect(), now = performance.now(), last = window.__heldSince;
    const under = bar ? bar.getBoundingClientRect().bottom + 8 : 8;
    if (r.top < under || r.bottom > innerHeight - 8) { el.scrollIntoView({ block: 'center', inline: 'nearest' }); window.__heldSince = null; return false; }
    if (!last || Math.abs(last.top - r.top) > 0.5) { window.__heldSince = { top: r.top, since: now }; return false; }
    return now - last.since >= (window.__STILL || 500);
  }, null, { polling: 200, timeout: 40000 });
}
async function once(browser, id) {
  const p = await browser.newPage({ viewport: { width: 1280, height: 700 } });
  try {
    await p.addInitScript(r => { window.__REC = r[0]; window.__STILL = r[1]; }, [args.rec !== "0", +(args.still || 500)]);
    await p.addInitScript(tracer);
    await open(p, '');
    const sid = await p.locator('details.scenario', { hasText: 'Scenario 40.1' }).first().getAttribute('data-stable-id');
    await open(p, '#sid-' + sid);
    if (+args.cut) await p.evaluate(n => [...document.querySelectorAll('details.feature')].slice(0, n).forEach(f => f.remove()), +args.cut);
    await p.evaluate(s => window.__T.arm(s), sid);
    await p.mouse.click(4, 400);
    await p.locator(".fold-btn.fold-expand[data-fold='features']").first().click();
    const sc = p.locator(`details.scenario[data-stable-id='${sid}']`);
    const link = p.locator('details.scenario', { hasText: 'Scenario 40.2' }).first().locator(':scope > summary a.scenario-link');
    if (+args.stall) await p.evaluate(ms => addEventListener('scroll', () => setTimeout(() => {
      const t = performance.now(); window.__T.ev.push([window.__T.now(), 'stall begins']); while (performance.now() - t < ms); window.__T.ev.push([window.__T.now(), 'stall ends']); }, 0), { once: true }), +args.stall);
    await inViewAndStill(p, link);
    await sc.evaluate(s => addEventListener('pointerdown', () => {
      window.__T.ev.push([window.__T.now(), 'pointerdown', scrollY]);
      const L = window.__T.place().line; window.__T.atDown = {};
      document.querySelectorAll('details.feature, details.scenario, details.scenario [id]').forEach(e => { const a = window.kronikol_nav.address(e); if (a) window.__T.atDown[JSON.stringify(a)] = e.getBoundingClientRect().top - L; });
      window.__atClick = { t: window.__T.now(), top: s.getBoundingClientRect().top, y: scrollY, snap: window.__T.snap(), place: window.__T.place() };
    }, { capture: true, once: true }));
    await p.evaluate(() => addEventListener('pointerdown', () => {
      const h = history.state && history.state.kronikol, s = h && h.scroll; let real = null, el = null;
      if (s && s.at) { el = window.kronikol_nav.find(s.at); real = el ? el.getBoundingClientRect().top - window.__T.place().line : null; }
      window.__entry = { state: s, real };
    }, { capture: true, once: true }));
    let n = await count(p);
    await link.click();
    await settled(p, n);
    const at = await p.evaluate(() => window.__atClick);
    if (+args.short) {
      const { ev, fr, entry } = await p.evaluate(() => ({ ev: window.__T.ev, fr: window.__T.fr, entry: window.__entry }));
      const push = ev.findIndex(e => e[1] === 'pushState'), put = push > 0 ? JSON.parse(ev[push - 1][2]).scroll : null;
      const real = put && await p.evaluate(a => { const f = window.__T.atDown && window.__T.atDown[a]; return f === undefined ? null : f; }, JSON.stringify(put.at));
      const down = ev.find(e => e[1] === 'pointerdown')[0];
      const notes = ev.filter(e => e[1] === 'replaceState' && e[0] < down).map(e => e[0]), scr = ev.filter(e => e[1] === 'scroll' && e[0] < down).map(e => e[0]);
      const moves = fr.filter(f => f[0] < down).map(f => f[0]);
      return { id, off: put && real !== null ? put.dy - real : NaN, put, real, down, note: notes.pop(), scroll: scr.pop(), move: moves.pop(), at, trace: { ev, fr } };
    }
    await p.evaluate(async () => {
      for (let i = 0; i < 1000; i++) {
        scrollTo(0, Math.max(0, scrollY - innerHeight / 2)); const y = scrollY;
        await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
        if (y <= 0) break;
      }
    });
    n = await count(p);
    await p.goBack({ timeout: 60000 });
    await settled(p, n);
    const land = await p.evaluate(() => { const T = window.__T; T.ev.push([T.now(), 'READ']); T.diff(); return { snap: T.snap(), place: T.place(), tall: T.tall() }; });
    const off = land.snap.top - at.top;
    await p.waitForTimeout(500);
    const later = await p.evaluate(() => { window.__T.diff(); return { snap: window.__T.snap(), place: window.__T.place(), tall: window.__T.tall() }; });
    const trace = await p.evaluate(() => ({ ev: window.__T.ev, fr: window.__T.fr }));
    const saved = (trace.ev.filter(e => e[1] === 'popstate').pop() || [])[2];
    return { id, off, offLater: later.snap.top - at.top, saved: saved ? JSON.parse(saved).scroll : null, at, land, later, trace: Math.abs(off) > 2 || Math.abs(later.snap.top - at.top) > 2 || args.keep ? trace : undefined };
  } catch (e) { return { id, error: String(e).slice(0, 300) }; }
  finally { await p.close().catch(() => { }); }
}
(async () => {
  const end = Date.now() + seconds * 1000, out = [];
  await Promise.all([...Array(workers).keys()].map(async w => {
    let browser = args.fresh ? null : await pw[engine].launch({ headless: true });
    for (let i = 0; Date.now() < end; i++) {
      if (args.fresh) browser = await pw[engine].launch({ headless: true });
      const r = await once(browser, w + '.' + i); out.push(r);
      if (args.fresh) await browser.close();
      if (+args.short && !r.error) { if (!(Math.abs(r.off) <= 2)) console.log(r.id, `saved ${r.put && r.put.dy} px, real ${r.real} px: stale by ${r.off}; at ${JSON.stringify(r.put && r.put.at)}; scroll +0, note +${(r.note - r.scroll).toFixed(0)}, last move +${(r.move - r.scroll).toFixed(0)}, press +${(r.down - r.scroll).toFixed(0)} ms`); continue; }
      const tag = r.error ? 'ERROR ' + r.error.split('\n')[0] : `off ${r.off.toFixed(1)} later ${r.offLater.toFixed(1)} saved ${JSON.stringify(r.saved)} atClick ${r.at.place.at} ${r.at.place.dy.toFixed(1)}`;
      if (r.error || Math.abs(r.off) > 2 || Math.abs(r.offLater) > 2) console.log(r.id, tag);
    }
    if (!args.fresh) await browser.close();
  }));
  fs.writeFileSync(path.join(__dirname, args.out || 'out/run.json'), JSON.stringify(out));
  const ok = out.filter(r => !r.error);
  if (+args.short) { const q = ok.map(r => r.note - r.scroll).sort((a, b) => a - b), m = ok.map(r => r.move - r.scroll).sort((a, b) => a - b), d = ok.map(r => r.down - r.note).sort((a, b) => a - b), md = a => a.length ? a[a.length >> 1].toFixed(0) : '-';
    console.log(`${engine}${args.stall ? ' stall ' + args.stall : ''}: ${out.length} runs, ${ok.filter(r => !(Math.abs(r.off) <= 2)).length} saved a stale place, ${out.length - ok.length} errors; medians after the scroll: note ${md(q)} ms, last move ${md(m)} ms (max ${m.length ? m[m.length - 1].toFixed(0) : '-'}); press ${md(d)} ms after the note`); return; }
  console.log(`${engine}: ${out.length} runs, ${ok.filter(r => Math.abs(r.off) > 2).length} off when read, ${ok.filter(r => Math.abs(r.offLater) > 2).length} off 0.7 s later, ${out.length - ok.length} errors`);
})();
