// could one failure rate have made both stretches of runs? Fisher's exact test, one-sided
const lf = n => { let s = 0; for (let i = 2; i <= n; i++) s += Math.log(i); return s; };
const p = (a, b, c, d) => { const n = a + b + c + d; let t = 0; for (let x = a; x <= Math.min(a + b, a + c); x++) { const A = x, B = a + b - x, C = a + c - x, D = d - a + x; if (B < 0 || C < 0 || D < 0) continue; t += Math.exp(lf(a + b) + lf(c + d) + lf(a + c) + lf(b + d) - lf(n) - lf(A) - lf(B) - lf(C) - lf(D)); } return t; };
console.log('6 of 18 (5 to 7 Nov) against 0 of 75 (24 Oct to 2 Nov): p =', p(6, 12, 0, 75).toExponential(1));
console.log('6 of 18 against 2 of 99 (24 Oct to 5 Nov): p =', p(6, 12, 2, 97).toExponential(1));
