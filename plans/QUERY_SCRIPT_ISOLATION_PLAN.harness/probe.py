"""Runs a query.cs under a repository's own build settings and says what came out.

A case is a small repository: a dict of files. The script goes where a run writes it, below the test project's bin.
Each run is judged against the answer the tool gives, byte for byte:
  clean     exit code and stdout are the answer's
  polluted  the answer is there, with something else on stdout
  failed    no answer
Used by the other scripts here; run nothing by itself.
"""
import concurrent.futures as cf, hashlib, os, pathlib, re, shutil, subprocess, time

REPORTS = 'tests/Shop.Tests/bin/Debug/net10.0/Reports'

def write(root, files):
    for name, text in files.items():
        p = pathlib.Path(root, name); p.parent.mkdir(parents=True, exist_ok=True)
        p.write_bytes(text.encode('utf-8'))

def environment(dotnet, scratch, extra=None):
    env = dict(os.environ)
    for k in list(env):
        if k.upper() in ('NUGET_PACKAGES', 'MSBUILDSDKSPATH', 'MSBUILDEXTENSIONSPATH', 'DOTNET_HOST_PATH', 'DOTNET_ROOT', 'CLAUDECODE') or k.upper().startswith('CLAUDE'):
            del env[k]
    tmp = str(pathlib.Path(scratch, 'tmp')); os.makedirs(tmp, exist_ok=True)
    env.update(DOTNET_ROOT=str(pathlib.Path(dotnet).parent), DOTNET_NOLOGO='1', DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_CLI_UI_LANGUAGE='en',
               DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1', DOTNET_GENERATE_ASPNET_CERTIFICATE='false', MSBUILDDISABLENODEREUSE='1', TMP=tmp, TEMP=tmp)
    for k, v in (extra or {}).items():
        if v is None: env.pop(k, None)
        else: env[k] = v
    return env

def run(dotnet, cwd, args, env, timeout=240):
    start = time.time()
    try:
        p = subprocess.run([dotnet, *args], cwd=cwd, env=env, stdin=subprocess.DEVNULL, capture_output=True, timeout=timeout)
        return p.returncode, p.stdout, p.stderr, time.time() - start
    except subprocess.TimeoutExpired as e:
        return -9, e.stdout or b'', (e.stderr or b'') + b'\nTIMED OUT', time.time() - start

def judge(expected, code, out):
    if code == 0 and out == expected: return 'clean'
    if expected and expected.strip() in out.replace(b'\r\n', b'\n') or expected.strip() in out: return 'polluted'
    return 'failed'

CODE = re.compile(rb'\b(?:warning|error) ?([A-Z]{2,}[0-9]{2,5})?', re.I)

def codes(out):
    """The diagnostic codes of what is on stdout beside the answer, with how many times each came."""
    found = {}
    for line in out.splitlines():
        m = re.search(rb'\b(warning|error)\s+([A-Za-z]+[0-9]+)?\s*:', line)
        if m:
            key = m.group(1).decode() + ' ' + (m.group(2) or b'(none)').decode()
            found[key] = found.get(key, 0) + 1
    return ', '.join(f'{k} x{v}' for k, v in found.items())
