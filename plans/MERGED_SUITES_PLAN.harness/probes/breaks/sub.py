"""sub(path, [(old, new), ...]): each old text once in the file, LF kept."""
def sub(path, pairs):
    b = open(path, 'rb').read().decode('utf-8')
    assert '\r\n' not in b, path
    for a, c in pairs:
        n = b.count(a)
        assert n == 1, (path, n, a[:120])
        b = b.replace(a, c)
    open(path, 'wb').write(b.encode('utf-8'))
