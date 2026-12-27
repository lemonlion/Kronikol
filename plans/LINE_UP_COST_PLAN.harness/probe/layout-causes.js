// Which code asks for each layout of a toggle back to a drawn state: Chromium's timeline, with the script stack of each.
// node layout-causes.js <page> <state>
const { open } = require('./lib.js');
const [file, state] = process.argv.slice(2);
(async () => {
  const p = await open(file, { probe: false, width: 1920, height: 1080 });
  const other = state === 'collapsed' ? 'truncated' : 'collapsed';
  for (const s of [state, other]) await p.toggle(s);
  await p.settle();
  await p.browser.startTracing(p.page, { categories: ['devtools.timeline', 'disabled-by-default-devtools.timeline', 'disabled-by-default-devtools.timeline.stack'] });
  const t = await p.toggle(state);
  const events = JSON.parse((await p.browser.stopTracing()).toString()).traceEvents.filter(e => e.name === 'Layout' && (e.ph === 'X' || e.ph === 'B'));
  const by = {};
  for (const e of events) {
    const st = (e.args.beginData && e.args.beginData.stackTrace) || [];
    const names = st.map(f => f.functionName || '(anonymous)').slice(0, 5).join(' < ') || 'the frame itself (no script asked)';
    by[names] = (by[names] || 0) + 1;
  }
  const parts = await p.page.evaluate(() => document.querySelector("[data-diagram-type='plantuml']").querySelectorAll(':scope > .puml-fragment').length);
  console.log(`${state}: ${parts} parts, ${t.layouts} layouts counted, ${events.length} in the trace`);
  for (const [n, k] of Object.entries(by).sort((a, b) => b[1] - a[1])) console.log(`  ${String(k).padStart(3)}  ${n}`);
  await p.close();
})().catch(e => { console.error(String(e).slice(0, 400)); process.exit(1); });
