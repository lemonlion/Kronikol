// A tap and a service in Node, in a process of their own: /a calls /b on a second listener. Every time is Date.now(), as probe M's tap writes it; hi is the same instant finer.
import http from 'node:http'
const port = Number(process.argv[2]), hi = () => performance.timeOrigin + performance.now(), agent = new http.Agent({ keepAlive: true })
const get = (p, path) => new Promise((ok) => http.get({ port: p, path, agent, host: '127.0.0.1' }, (r) => { r.resume(); r.on('end', ok) }))
const spin = (ms) => { const t = performance.now(); while (performance.now() - t < ms); }
http.createServer((q, r) => { r.end('b') }).listen(port + 1, '127.0.0.1')
http.createServer(async (q, r) => {
  if (q.url === '/stop') { r.end(); process.exit(0) }
  const aReq = Date.now(), d = Number(new URL(q.url, 'http://x').searchParams.get('d') ?? 0); if (d) spin(d)
  const bReq = Date.now(); await get(port + 1, '/'); const bRes = Date.now()
  r.setHeader('content-type', 'application/json'); r.end(JSON.stringify({ aReq, bReq, bRes, aRes: Date.now(), at: hi() }))
}).listen(port, '127.0.0.1', () => console.log('up'))
