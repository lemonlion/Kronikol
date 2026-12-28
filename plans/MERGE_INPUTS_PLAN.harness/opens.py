import json, os, shutil, sys, time
root = sys.argv[1]; n = int(sys.argv[2])
shutil.rmtree(root, ignore_errors=True); os.makedirs(root)
body = json.dumps({"name": "x", "dependencies": {"a%d" % i: "^1.0.0" for i in range(25)}}, indent=2).encode()
t = time.time()
for i in range(n):
    with open(os.path.join(root, "f%05d.json" % i), "wb") as f: f.write(body)
print("write %d files: %.1f s" % (n, time.time() - t))
for k in (1, 2):
    t = time.time()
    for i in range(n):
        with open(os.path.join(root, "f%05d.json" % i), "rb") as f: json.loads(f.read())
    print("open, read and parse each, pass %d: %.1f s, %.2f ms a file" % (k, time.time() - t, 1000 * (time.time() - t) / n))
t = time.time(); shutil.rmtree(root); print("delete: %.1f s" % (time.time() - t))
