// A return to a page barely taller than the window: the bar's height, the page's and every scroll the page makes, by frame.
const path = require('path');
const args = {}; for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^--/, '')] = process.argv[i + 1];
const pw = require(require('os').homedir() + '/.nuget/packages/microsoft.playwright/1.59.0/.playwright/package');
const file = f => 'file:///' + path.resolve(f).replace(/\\/g, '/');
const settled = p => p.waitForFunction(() => parseInt(document.documentElement.getAttribute('data-kron-nav') || '0', 10) > 0, null, { polling: 30, timeout: 30000 });
(async () => {
  const b = await pw.chromium.launch({ headless: true });
  const p = await (await b.newContext({ viewport: { width: 1280, height: 700 } })).newPage(), url = file(args.page);
  await p.addInitScript(() => {
    const L = window.__L = [], t0 = performance.now(), to = window.scrollTo; let last = '';
    const say = w => { const b = document.querySelector('.toolbar-row.report-nav'), s = document.querySelector('a.step-attachment'); if (!b || !s) return; const k = [w, 'y', scrollY.toFixed(1), 'bar', b.getBoundingClientRect().height.toFixed(1), 'nav-h', getComputedStyle(document.documentElement).getPropertyValue('--kron-nav-h'), 'page', document.documentElement.scrollHeight, 'body', document.body.getBoundingClientRect().height.toFixed(1), 'file', s.getBoundingClientRect().top.toFixed(1), typeof _landing === 'undefined' ? '' : _landing ? 'held' : 'free'].join(' '); if (k !== last && L.length < 60) { L.push('+' + Math.round(performance.now() - t0) + ' ' + k); last = k; } };
    window.scrollTo = function (o) { say('before scrollTo ' + JSON.stringify(o && o.top !== undefined ? Math.round(o.top * 10) / 10 : o)); const r = to.apply(this, arguments); say('after it'); return r; };
    addEventListener('scroll', () => say('scroll event'), true);
    (function tick() { say('frame'); requestAnimationFrame(tick); })();
  });
  await p.goto(url); await settled(p); const sid = await p.evaluate(() => document.querySelector('a.step-attachment').closest('details.scenario').getAttribute('data-stable-id'));
  await p.goto(file('pages/before.html')); await p.goto(url + '#sid-' + sid); await settled(p); await p.waitForTimeout(700);
  await p.evaluate(to => { document.querySelector('a.step-attachment').href = to; window.__L.length = 0; const say = w => { const b = document.querySelector('.toolbar-row.report-nav'), s = document.querySelector('a.step-attachment'), c = s.closest('details.scenario'); const L = JSON.parse(sessionStorage.out || '[]'); L.push(w + ' y ' + scrollY.toFixed(1) + ' page ' + document.documentElement.scrollHeight + ' file ' + s.getBoundingClientRect().top.toFixed(1) + ' card ' + c.getBoundingClientRect().height.toFixed(1) + ' ' + (c.style.contentVisibility || 'auto') + (_landing ? ' held' : ' free') + ' saved ' + JSON.stringify(((history.state || {}).kronikol || {}).scroll)); sessionStorage.out = JSON.stringify(L); }; sessionStorage.out = '[]'; say('at rest');
    for (const k of ['pointermove', 'mouseover', 'pointerdown', 'mousedown', 'focusin', 'pointerup', 'click', 'scroll']) addEventListener(k, () => say(k + ' (capture)'), true);
    let was = scrollY; const D = Object.getOwnPropertyDescriptor(Element.prototype, 'scrollTop'); for (const n of ['scrollTo', 'scrollBy']) { const r = window[n]; window[n] = function () { say(n + ' ' + JSON.stringify(arguments[0]) + ' by ' + (new Error().stack.split('\n')[2] || '').trim().slice(0, 80)); return r.apply(this, arguments); }; }
    for (const n of ['scrollIntoView', 'focus']) { const r = (n === 'focus' ? HTMLElement : Element).prototype[n]; (n === 'focus' ? HTMLElement : Element).prototype[n] = function () { say(n + ' of ' + this.className); return r.apply(this, arguments); }; }
    (function tick() { if (scrollY !== was) { say('frame, moved from ' + was); was = scrollY; } requestAnimationFrame(tick); })(); }, file('pages/other.html'));
  console.log('left at ', await p.evaluate(() => 'y ' + scrollY + ' file ' + document.querySelector('a.step-attachment').getBoundingClientRect().top.toFixed(1) + ' ' + JSON.stringify(history.state.kronikol.scroll)));
  await p.locator('a.step-attachment').first().hover(); await p.waitForTimeout(400); await p.evaluate(() => { const L = JSON.parse(sessionStorage.out); L.push('---- hovered; now the press'); sessionStorage.out = JSON.stringify(L); }); await p.mouse.down(); await p.waitForTimeout(300); await p.mouse.up(); await p.waitForTimeout(600); console.log('   ' + (await p.evaluate(() => JSON.parse(sessionStorage.out || '[]'))).join('\n   ')); await p.goBack({ waitUntil: 'commit' }); await settled(p); await p.waitForTimeout(900);
  console.log('came to ', await p.evaluate(() => 'y ' + scrollY + ' file ' + document.querySelector('a.step-attachment').getBoundingClientRect().top.toFixed(1)));
  console.log('   ' + (await p.evaluate(() => window.__L)).slice(0, 26).join('\n   '));
  await b.close();
})().catch(e => { console.log(String(e).split('\n')[0]); process.exit(1); });
