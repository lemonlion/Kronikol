# As mutate.py, without a build: the page's scripts are embedded in Kronikol.dll as plain text, so a rule is taken out of a
# copy of the library itself, the text made up to its length with spaces.   python mutate2.py [name ...]
import subprocess, sys, os, shutil, re, time
S=os.environ['KRONIKOL_235'].rstrip('/')+'/'; B=S+'bins/mut/'; SRC=S+'bins/proto/Kronikol.dll'
BF='BackForwardRestoreTests.'
M=[
 ('export',   'the export keeps this page\'s heights', "        el.style.minHeight = el.style.boxSizing = '';\n", "", ['ExportFilteredHtmlRenderingTests.A_height_the_page_holds*']),
 ('early',    'a scroll in the first frames is taken for the reader\'s', "early = 10;", "early = 0;", [BF+'R24*']),
 ('tall',     'the diagram\'s height is not saved', "return out.length ? out : undefined;", "return undefined;", [BF+'R19*']),
 ('reserve',  'the height is not given back', "        reserve(saved.tall);\n", "", [BF+'R19*']),
 ('twice',    'a box still waiting does not count as drawn', "if (!box.querySelector('svg') && !box._reserved) return;", "if (!box.querySelector('svg')) return;", [BF+'R19*']),
 ('part',     'a part keeps its address', "        if (el.classList && el.classList.contains('puml-fragment')) return null;\n", "", [BF+'R19*']),
 ('zoom',     'the zoom keeps a place of its own during a landing', "        if (window._landing) return null;\n", "", [BF+'R19*']),
 ('layout',   'nothing is laid out before it is aimed at', "        c.style.contentVisibility = 'visible';\n", "", ['StableIdDeepLinkTests.A_sid_link_far_down_to_a_scenario_taller*', BF+'R19*']),
 ('status',   'the status line can be the anchor', "white-space:nowrap;overflow-anchor:none'", "white-space:nowrap'", [BF+'R20*', BF+'R19*']),
 ('anchoring','the browser anchors too while a landing is held', "    root.style.overflowAnchor = 'none';\n    ends.forEach", "    ends.forEach", [BF+'R20*', BF+'R19*']),
]
env=dict(os.environ, KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off', PLAYWRIGHT_BROWSERS_PATH=S+'only-chromium')
dll=open(SRC,'rb').read(); want=sys.argv[1:]
for name,what,a,b,facts in M:
    if want and name not in want: continue
    x=a.encode(); n=dll.count(x)
    if n!=1: print(f'{name}: the text is there {n} times',flush=True); continue
    y=b.encode(); y=y+b' '*(len(x)-len(y)) if not b.endswith('ends.forEach') else b' '*(len(x)-len(y))+y
    assert len(x)==len(y); open(B+'Kronikol.dll','wb').write(dll.replace(x,y)); t=time.time()
    cmd=[B+'Kronikol.Tests.EndToEnd.exe','-noLogo','-noColor','-reporter','verbose','-parallel','none']
    for f in facts: cmd+=['-method','Kronikol.Tests.EndToEnd.'+f]
    out=subprocess.run(cmd,cwd=B,env=env,capture_output=True,text=True,encoding='utf-8',errors='replace').stdout
    open(S+'out/mut2-'+name+'.txt','w',encoding='utf-8').write(out)
    if 'threw in InitializeAsync' in out or 'DirectoryNotFoundException' in out or not re.search(r'Total: ',out):
        print(f'INVALID  {name}: the browser or a folder was missing, nothing was tried',flush=True); continue
    bad=[re.sub(r'.*EndToEnd\.\w+\.','',l).replace(' [FAIL]','') for l in out.splitlines() if '[FAIL]' in l]; tot=re.search(r'Total: (\d+).*?Failed: (\d+), Skipped: (\d+)',out)
    print(f"{'TIMED OUT' if bad and all('TimeoutException' in w for w in re.findall(r'\[FAIL\]\s+(.*)',out)) and name not in ('tall','reserve','twice','part','layout') else 'CAUGHT  ' if bad else 'SURVIVED'} {name}: {what}. {tot.groups() if tot else '?'} (total, failed, skipped) {time.time()-t:.0f} s", *['\n      '+re.sub(r'^(R\d+)_\w+',r'\1',z)[:110] for z in bad], flush=True)
shutil.copy(SRC,B+'Kronikol.dll')
