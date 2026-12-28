#!/usr/bin/env python3
"""A smart-HTTP git origin holding a private and a public repository, for HISTORY_ACTION_MACHINE_PLAN.

HISTORY_ACTION_PLAN.harness/githttp.py with three things added: a repository anyone may read, a log line that says
whose credential each request carried, and what Windows needs to start `git http-backend`.

Usage: origin.py <project-root> <port-file> <log-file>
  <project-root>/octo/private.git   every request needs a credential the server knows
  <project-root>/octo/public.git    a read needs none; a push does. A credential the server does not know is a 401
                                    even for a read, as github.com answers (results-github.txt)
  /moved/<the rest>                 redirects to <the rest>, as github.com does for a renamed repository

Only the harness's own git is served (common.sh's GIT_HTTP_USER_AGENT). Any other program's is told there is no repository, and is
not logged: an editor that fetches in every new repository of the machine, answered 401, has its credential manager asked.

The job's token is GITHTTP_TOKEN (user x-access-token). The machine's own identity, which only its credential helper
holds, is GITHTTP_MACHINE (user:password). The port it took goes into <port-file>. No secret is logged.
"""
import base64, os, subprocess, sys, threading
from http.server import ThreadingHTTPServer, BaseHTTPRequestHandler

root, port_file, log_path = sys.argv[1:4]
token = os.environ['GITHTTP_TOKEN']
machine = os.environ['GITHTTP_MACHINE']
lock = threading.Lock()


def identity(header):
    if not header or not header.lower().startswith('basic '):
        return 'unknown'
    try:
        pair = base64.b64decode(header[6:].strip()).decode('utf-8')
    except (ValueError, UnicodeDecodeError):
        return 'unknown'
    return 'job-token' if pair == f'x-access-token:{token}' else 'machine-user' if pair == machine else 'unknown'


class Handler(BaseHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'

    def log_message(self, *args):
        pass

    def body(self):
        if self.headers.get('Transfer-Encoding', '').lower() == 'chunked':
            data = bytearray()
            while True:
                size = int(self.rfile.readline().split(b';')[0].strip(), 16)
                if size == 0:
                    while self.rfile.readline() not in (b'\r\n', b'\n', b''):
                        pass
                    return bytes(data)
                data += self.rfile.read(size)
                self.rfile.readline()
        length = int(self.headers.get('Content-Length') or 0)
        return self.rfile.read(length) if length else b''

    def reply(self, status, headers, payload, who):
        self.send_response(status)
        for name, value in headers:
            self.send_header(name, value)
        self.send_header('Content-Length', str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)
        if who == 'stranger':
            return
        with lock, open(log_path, 'a', encoding='utf-8') as log:
            log.write(f'{self.command} {self.path.split("?")[0]} {status} {who} auth-headers={len(self.headers.get_all("Authorization") or [])}\n')

    def serve(self):
        data = self.body()
        path, _, query = self.path.partition('?')
        if self.headers.get('User-Agent') != 'git/the-harness':
            return self.reply(404, [], b'', 'stranger')
        if path.startswith('/moved/'):  # a renamed repository: github.com redirects git to the new name
            return self.reply(301, [('Location', self.path[len('/moved'):])], b'', 'redirected')
        sent = self.headers.get_all('Authorization') or []
        who = identity(sent[0]) if sent else 'anonymous'
        writes = 'git-receive-pack' in path or 'service=git-receive-pack' in query
        if who == 'unknown' or (who == 'anonymous' and (writes or '/public.git' not in path)):
            return self.reply(401, [('WWW-Authenticate', 'Basic realm="harness"')], b'Unauthorized\n', who)
        env = {'PATH': os.environ['PATH'], 'GIT_PROJECT_ROOT': root, 'GIT_HTTP_EXPORT_ALL': '1',
               'GIT_CONFIG_NOSYSTEM': '1', 'GIT_CONFIG_GLOBAL': os.devnull, 'HOME': root,
               'REQUEST_METHOD': self.command, 'PATH_INFO': path, 'QUERY_STRING': query,
               'CONTENT_TYPE': self.headers.get('Content-Type', ''), 'CONTENT_LENGTH': str(len(data)),
               'REMOTE_USER': who, 'REMOTE_ADDR': '127.0.0.1'}
        for name in ('SystemRoot', 'TEMP', 'TMP'):
            if os.environ.get(name):
                env[name] = os.environ[name]
        for name in ('Content-Encoding', 'Git-Protocol'):
            if self.headers.get(name):
                env['HTTP_' + name.upper().replace('-', '_')] = self.headers[name]
        out = subprocess.run(['git', 'http-backend'], input=data, env=env, capture_output=True).stdout
        head, _, payload = out.partition(b'\r\n\r\n') if b'\r\n\r\n' in out else out.partition(b'\n\n')
        status, headers = 200, []
        for line in head.decode('latin-1').splitlines():
            name, _, value = line.partition(':')
            if name.lower() == 'status':
                status = int(value.strip().split()[0])
            elif name:
                headers.append((name, value.strip()))
        self.reply(status, headers, payload, who)

    do_GET = do_POST = serve


ThreadingHTTPServer.daemon_threads = True
server = ThreadingHTTPServer(('127.0.0.1', 0), Handler)
with open(port_file + '.tmp', 'w', encoding='utf-8') as f:
    f.write(str(server.server_port))
os.replace(port_file + '.tmp', port_file)
server.serve_forever()
