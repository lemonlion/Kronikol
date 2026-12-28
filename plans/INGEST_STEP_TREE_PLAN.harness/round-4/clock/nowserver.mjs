import net from 'node:net'
net.createServer((s) => { s.setNoDelay(true); s.on('data', () => s.write(JSON.stringify([Date.now(), performance.timeOrigin + performance.now()]) + '\n')); s.on('error', () => {}) }).listen(Number(process.argv[2]), '127.0.0.1')
setTimeout(() => process.exit(0), Number(process.argv[3] ?? 60) * 1000)
