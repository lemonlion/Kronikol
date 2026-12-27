// as detrend.js, with the way (lined up or not) in the fit too, so that what is left cannot be the cost of lining up
const fs = require('fs'), path = require('path');
const h = JSON.parse(fs.readFileSync(path.join(process.argv[2], 'fact-history.json'), 'utf8')).filter(o => o.kinds && Object.keys(o.kinds).length === 4);
const cols = [];
for (let r = 1; r <= 7; r++) for (const up of r % 2 === 0 ? [true, false] : [false, true]) for (const st of ['collapsed', 'truncated']) cols.push({ r, up, st });
const mean = v => v.reduce((a, b) => a + b, 0) / v.length;
const corr = (a, b) => { const ma = mean(a), mb = mean(b); let s = 0, x = 0, y = 0; a.forEach((_, i) => { s += (a[i] - ma) * (b[i] - mb); x += (a[i] - ma) ** 2; y += (b[i] - mb) ** 2; }); return s / Math.sqrt(x * y); };
const fit = [];
const residuals = h.map(o => {
  const y = cols.map(c => Math.log(o.kinds[`${c.up ? 'lined up' : 'not'}/${c.st}`][c.r - 1]));
  const X = cols.map((c, i) => { const t = i / 27 - .5; return [1, c.st === 'collapsed' ? 1 : 0, t, t * t, c.up ? 1 : 0]; });
  const k = 5, A = Array.from({ length: k }, () => Array(k + 1).fill(0));
  X.forEach((x, i) => { for (let a = 0; a < k; a++) { for (let b = 0; b < k; b++) A[a][b] += x[a] * x[b]; A[a][k] += x[a] * y[i]; } });
  for (let p = 0; p < k; p++) for (let q = 0; q < k; q++) if (q !== p) { const f = A[q][p] / A[p][p]; for (let z = p; z <= k; z++) A[q][z] -= f * A[p][z]; }
  const b = A.map((r, i) => r[k] / r[i]); fit.push(b[4]);
  return y.map((v, i) => v - X[i].reduce((a, x, j) => a + x * b[j], 0));
});
const pm = R => { const c = []; for (let i = 0; i < R.length; i++) for (let j = i + 1; j < R.length; j++) c.push(corr(R[i], R[j])); return mean(c); };
let seed = 11; const rnd = () => (seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648;
const sh = v => { const a = [...v]; for (let i = a.length - 1; i > 0; i--) { const j = Math.floor(rnd() * (i + 1)); [a[i], a[j]] = [a[j], a[i]]; } return a; };
const seen = pm(residuals); let ge = 0; for (let b = 0; b < 2000; b++) if (pm(residuals.map(sh)) >= seen) ge++;
console.log(`with the way fitted out too: mean correlation ${seen.toFixed(2)}, reached by shuffles ${ge} in 2000; fitted lined-up effect per run: ${fit.map(x => (100 * x).toFixed(0) + '%').join(' ')}; residual sd ${(100 * Math.sqrt(mean(residuals.flat().map(x => x * x)))).toFixed(0)}%`);
