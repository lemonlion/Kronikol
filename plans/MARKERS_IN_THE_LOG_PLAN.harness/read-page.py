"""Prints the log sections of a DiagnosticReport.html as text: python read-page.py <DiagnosticReport.html> [rows per table]"""
import html, re, sys

sys.stdout.reconfigure(encoding="utf-8", newline="\n")
page = open(sys.argv[1], encoding="utf-8").read()
rows = int(sys.argv[2]) if len(sys.argv) > 2 else 6
start = page.index("<h2>Request/Response Log Summary")
end = page.index("<h2>Activity Spans", start)
part = page[start:end]
# one line per heading, paragraph, list item and table row; each table and list cut to the rows asked for
shown = 0
for tag, attrs, body in re.findall(r"<(h2|h3|p|li|tr)([^>]*)>(.*?)</\1>", part, re.S):
    text = html.unescape(re.sub(r"<[^>]+>", "", re.sub(r"</t[dh]>\s*<t[dh]>", " | ", body))).strip()
    if tag in ("h2", "h3", "p"):
        shown = 0
        print(("" if tag == "p" else "\n") + text)
        continue
    shown += 1
    if shown <= rows + (1 if tag == "tr" else 0):
        print("   ", text if text.split(" | ")[0] else "(blank) " + text)
    elif shown == rows + (2 if tag == "tr" else 1):
        print("    ...")
