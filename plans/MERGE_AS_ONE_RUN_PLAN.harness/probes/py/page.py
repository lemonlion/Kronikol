# Reads a decoded Kronikol page: title, heading, component source, model. usage: page.py <plain.html>
import sys, re, json, gzip, base64, html
sys.stdout.reconfigure(encoding="utf-8")
t = open(sys.argv[1], encoding="utf-8").read()
print("title   :", re.search(r"<title>(.*?)</title>", t, re.S).group(1))
h1 = re.search(r"<h1[^>]*>(.*?)</h1>", t, re.S)
print("h1      :", re.sub(r"<[^>]+>", "", h1.group(1)).strip()[:120] if h1 else None)
m = re.search(r'<div id="component-diagram"[^>]*><div class="timeline-header component-header">(.*?) <span', t, re.S)
print("heading :", html.unescape(m.group(1)) if m else "NO COMPONENTS TAB")
print("controls:", re.findall(r'<span class="tl-seg" role="group" aria-label="([^"]+)"', t[t.find('id="component-diagram"'):] if m else ""))
mm = re.search(r'<script id="component-diagram-model" type="application/json">(.*?)</script>', t, re.S)
if mm:
    model = json.loads(mm.group(1))
    print("model   : components", len(model["components"]), "connections", len(model["connections"]), "scenarios", len(model.get("scenarios", [])))
