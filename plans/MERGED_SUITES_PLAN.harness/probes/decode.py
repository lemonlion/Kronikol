# decode.py: a report page's body out of its kron-frame-page element, the tool's build string made one
import re,base64,sys
from compression import zstd
def page(path):
    s=open(path,encoding='utf-8').read(); m=re.search(r'id="kron-frame-page"[^>]*>([^<]+)<',s)
    body=zstd.decompress(base64.b64decode(re.sub(r'\s','',m.group(1)))).decode('utf-8') if m else ''
    return re.sub(r'5\.35\.2(\+[0-9a-f]{40})?','5.35.2',(s[:m.start()]+s[m.end():] if m else s)+body)
if __name__=='__main__':
    import difflib
    a,b=page(sys.argv[1]),page(sys.argv[2])
    d=[l for l in difflib.unified_diff(a.split('\n'),b.split('\n'),lineterm='',n=0) if not l.startswith(('---','+++','@@'))]
    print(len(a),len(b),len(d),'changed line(s)'); print('\n'.join(x[:200] for x in d[:40]))
