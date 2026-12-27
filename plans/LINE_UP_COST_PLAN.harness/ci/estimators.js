// the issue's proposals on the eight failing runs' own toggles: which estimator would have passed them, and how sure each is
const fs = require('fs'), path = require('path');
const h = JSON.parse(fs.readFileSync(path.join(process.argv[2], 'fact-history.json'), 'utf8')).filter(o => o.kinds && Object.keys(o.kinds).length === 4);
const S = ['collapsed', 'truncated'], mean = v => v.reduce((a, b) => a + b, 0) / v.length;
const med = v => { const s = [...v].sort((a, b) => a - b); return s.length % 2 ? s[(s.length - 1) / 2] : (s[s.length / 2 - 1] + s[s.length / 2]) / 2; };
const half = v => { const s = [...v].sort((a, b) => a - b); return mean(s.slice(0, Math.ceil(s.length / 2))); };
const E = {
  'quicker half (the fact)': k => S.reduce((a, s) => a + half(k['lined up/' + s]), 0) / S.reduce((a, s) => a + half(k['not/' + s]), 0) - 1,
  'fastest of each kind': k => S.reduce((a, s) => a + Math.min(...k['lined up/' + s]), 0) / S.reduce((a, s) => a + Math.min(...k['not/' + s]), 0) - 1,
  'median of paired ratios': k => med(S.flatMap(s => k['lined up/' + s].map((x, i) => x / k['not/' + s][i]))) - 1,
  'mean of paired log ratios': k => Math.exp(mean(S.flatMap(s => k['lined up/' + s].map((x, i) => Math.log(x / k['not/' + s][i]))))) - 1,
  'paired rounds, median': k => med(k['not/collapsed'].map((_, i) => (k['lined up/collapsed'][i] + k['lined up/truncated'][i]) / (k['not/collapsed'][i] + k['not/truncated'][i]))) - 1,
};
let seed = 5; const rnd = () => (seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648;
const pc = x => (100 * x).toFixed(1);
for (const [name, f] of Object.entries(E)) {
  const v = h.map(o => f(o.kinds)), sds = h.map(o => { const b = Array.from({ length: 1500 }, () => { const r = Array.from({ length: 7 }, () => Math.floor(rnd() * 7)); return f(Object.fromEntries(Object.entries(o.kinds).map(([n, x]) => [n, r.map(i => x[i])]))); }), m = mean(b); return Math.sqrt(mean(b.map(x => (x - m) ** 2))); });
  const over = h.filter((o, i) => v[i] > .05 + 34 * o.stretch / o.without).length;
  console.log(`${name.padEnd(27)} ${v.map(x => pc(x).padStart(6)).join('')} | over the 5% budget: ${over} of 8 | standard error ${pc(mean(sds))}% (rounds for +-1%: ${Math.ceil(7 * (mean(sds) / .01) ** 2)})`);
}
console.log('today\'s budget at these runs\' stretch: ' + h.map(o => pc(.05 * o.stretch + 34 * o.stretch / o.without) + '%').join(' '));
// how much slower would lining up have to get for today's budget to fail such a run? the runs' own toggles, rounds resampled, lined-up ones made slower
const f = E['quicker half (the fact)'], per = mean(h.map(o => o.without)) / 2; // a toggle of the quicker half, unlined
console.log(`a CI toggle here: ${per.toFixed(0)} ms (the quicker half, the eight runs' mean)`);
for (const slow of [0, .05, .1, .15, .2, .25, .3, .4]) {
  let fail = 0, fail5 = 0, n = 0;
  for (const o of h) { const bias = f(o.kinds), b0 = o.without; for (let b = 0; b < 1500; b++) { const r = Array.from({ length: 7 }, () => Math.floor(rnd() * 7)), k = Object.fromEntries(Object.entries(o.kinds).map(([n, x]) => [n, r.map(i => x[i] * (n.startsWith('lined') ? (1 + slow) / (1 + bias) : 1))]));
    const x = f(k), w = S.reduce((a, s) => a + half(k['not/' + s]), 0); n++; if (x > .05 * o.stretch + 34 * o.stretch / w) fail++; if (x > .05 + 34 * o.stretch / w) fail5++; } }
  console.log(`lining up really ${(slow * 100).toFixed(0).padStart(2)}% slower (${(slow * per).toFixed(0).padStart(4)} ms of a CI toggle): today's budget fails ${(100 * fail / n).toFixed(0).padStart(3)}% of runs, the 5% one ${(100 * fail5 / n).toFixed(0).padStart(3)}%`);
}
