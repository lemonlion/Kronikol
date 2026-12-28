// n busy loops for s seconds, then gone: node burn.js 10 45
const { Worker, isMainThread, workerData } = require('worker_threads');
if (isMainThread) { const n = +process.argv[2], s = +process.argv[3]; for (let i = 0; i < n; i++) new Worker(__filename, { workerData: s }); }
else { const end = Date.now() + workerData * 1000; let x = 0; while (Date.now() < end) for (let i = 0; i < 1e6; i++) x += Math.sqrt(i); }
