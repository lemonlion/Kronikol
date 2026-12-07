"""Sizes inside a compressed Kronikol report page (#244): the page frame's plain UTF-8 length (the `page` string
GenerateHtmlReportCore built, diagrams as tokens) and the diagram-source pieces' plain lengths, from each frame's
data-length attribute. Usage: python -I html_frames.py <merged.html> [<json bytes total>]"""
import re
import sys

path = sys.argv[1]
data = open(path, 'rb').read()
frames = re.findall(rb'<script id="(kron-frame-[a-z0-9-]+)"[^>]*?data-length="(\d+)"', data)
page = sum(int(n) for i, n in frames if i == b'kron-frame-page')
pieces = [int(n) for i, n in frames if i.startswith(b'kron-frame-diagrams-')]
total_json = int(sys.argv[2]) if len(sys.argv) > 2 else 0
ratio = (lambda x: f"{x / total_json:.3f}") if total_json else (lambda x: '')
print(f"html_file_bytes={len(data)}\tpage_plain_bytes={page}\tpage/json={ratio(page)}\tdiagram_pieces={len(pieces)}\t"
      f"diagram_plain_bytes={sum(pieces)}\tdiagrams/json={ratio(sum(pieces))}\tlargest_piece={max(pieces) if pieces else 0}")
