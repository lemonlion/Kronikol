# Each mutation takes one rule out of the prototype, builds Kronikol.dll and runs the facts that should notice, in Chromium only.
# python mutate.py [name ...]     needs mut-tree (an export of HEAD with both patches) and bins/mut (a copy of the test build)
import subprocess, sys, os, shutil, re, time
S=os.environ['KRONIKOL_235'].rstrip('/')+'/'
T=S+'mut-tree/'; R=T+'src/Kronikol/Reports/'; B=S+'bins/mut/'
NAV,UH,CSS='report-navigation-script.js','report-url-hash-function.js','stylesheets.css'
BF,FB='BackForwardRestoreTests.','FocusClearOfTheBarTests.'
M=[
 ('skip',       'the second-long skip put back in note', NAV, "        if (!current) return;\n        (memory[current.id] ||", "        if (!current) return;\n        if (window.__t && window.__y === scrollTop() && Date.now() - window.__t < 1000 && memory[current.id]) return; window.__t = Date.now(); window.__y = scrollTop();\n        (memory[current.id] ||", [BF+'R17*']),
 ('travel',     'the browser\'s Back takes no reading', NAV, "leave(null, !!entry);", "leave(null, false);", [BF+'R18*']),
 ('reread',     'leave reads again whenever a scroll is waiting', NAV, "        if (scrollTimer) { clearTimeout(scrollTimer); scrollTimer = 0; }\n        if (asLeft || !fresh) note();", "        if (scrollTimer) { clearTimeout(scrollTimer); scrollTimer = 0; note(); }\n        if (asLeft || !fresh) note();", [BF+'R23*']),
 ('unload',     'nothing written before the unload', NAV, "    window.addEventListener('beforeunload', keep);\n", "", [BF+'R22*']),
 ('keep',       'the page going away takes no reading', NAV, "        leave(null, true);\n        var hash = hashNow();", "        leave();\n        var hash = hashNow();", [BF+'R22*', BF+'R19*']),
 ('row',        'a closed scenario counts at 150 px', CSS, "        .scenario:not([open]) { contain-intrinsic-size: auto calc(var(--kron-fs-body) * 1.5); }\n", "", ['ScenarioInteractionTests.What_is_being_read*']),
 ('hold',       'a landing is not held', UH, "    _landing = held;\n", "    if (over) over(); return;\n    _landing = held;\n", [BF+'R20*']),
 ('wheel',      'the wheel lets nothing go', UH, "var ends = ['wheel', 'touchmove',", "var ends = ['touchmove',", [BF+'R21*']),
 ('foreign',    'someone else\'s scroll lets nothing go', UH, "    window.addEventListener('scroll', scrolled, { passive: true });\n", "", [BF+'R21*']),
 ('layout',     'nothing is laid out before it is aimed at', UH, "        if (c.localName !== 'details' || getComputedStyle(c).contentVisibility !== 'auto') continue;", "        continue;", ['StableIdDeepLinkTests.A_sid_link_far_down_to_a_scenario_taller*', BF+'R19*']),
 ('tall',       'the diagram\'s height is not saved', NAV, "        return out.length ? out : undefined;", "        return undefined;", [BF+'R19*']),
 ('reserve',    'the height is not given back', NAV, "        reserve(saved.tall);\n", "", [BF+'R19*']),
 ('twice',      'a box still waiting does not count as drawn', NAV, "if (!box.querySelector('svg') && !box._reserved) return;", "if (!box.querySelector('svg')) return;", [BF+'R19*']),
 ('part',       'a part keeps its address', NAV, "        if (el.classList && el.classList.contains('puml-fragment')) return null;\n", "", [BF+'R19*']),
 ('early',      'a scroll in the first frames is taken for the reader\'s', UH, "held = { stop: stop }, early = 10;", "held = { stop: stop }, early = 0;", [BF+'R24*']),
 ('zoom',       'the zoom keeps a place of its own during a landing', 'context-menu-script.js', "        if (window._landing) return null;\n", "", [BF+'R19*']),
 ('export',     'the export keeps this page\'s heights', 'report-export-function.js', "        el.style.minHeight = el.style.boxSizing = '';\n", "", ['ExportFilteredHtmlRenderingTests.A_height_the_page_holds*']),
 ('status',     'the status line can be the anchor', NAV, "white-space:nowrap;overflow-anchor:none'", "white-space:nowrap'", [BF+'R20*', BF+'R19*']),
 ('anchoring',  'the browser anchors too while a landing is held', UH, "    root.style.overflowAnchor = 'none';\n", "", [BF+'R20*', BF+'R19*']),
]
env=dict(os.environ, KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off', PLAYWRIGHT_BROWSERS_PATH=S+'only-chromium')
def run(filters):
    a=[B+'Kronikol.Tests.EndToEnd.exe','-noLogo','-noColor','-reporter','verbose','-parallel','none']
    for f in filters: a+=['-method','Kronikol.Tests.EndToEnd.'+f]
    return subprocess.run(a,cwd=B,env=env,capture_output=True,text=True,encoding='utf-8',errors='replace',timeout=900).stdout
want=sys.argv[1:]
for name,what,f,a,b,facts in M:
    if want and name not in want: continue
    p=R+f; src=open(p,'rb').read().decode('utf-8'); t=time.time()
    if src.count(a)!=1: print(f'{name}: the text is there {src.count(a)} times', flush=True); continue
    try:
        open(p,'wb').write(src.replace(a,b).encode('utf-8'))
        o=subprocess.run(['dotnet','build',T+'src/Kronikol/Kronikol.csproj','-c','Debug','-f','net10.0','-v','q','-nologo','-clp:ErrorsOnly','-m:3'],cwd=T,capture_output=True,text=True)
        if o.returncode: print(name,'did not build',o.stdout[-300:],flush=True); continue
        shutil.copy(T+'src/Kronikol/bin/Debug/net10.0/Kronikol.dll',B)
        out=run(facts); open(S+'out/mut-'+name+'.txt','w',encoding='utf-8').write(out)
    finally: open(p,'wb').write(src.encode('utf-8'))
    bad=[re.sub(r'.*EndToEnd\.\w+\.','',l).replace(' [FAIL]','')[:120] for l in out.splitlines() if '[FAIL]' in l]
    tot=re.search(r'Total: (\d+).*?Failed: (\d+), Skipped: (\d+)',out)
    print(f"{'CAUGHT  ' if bad else 'SURVIVED'} {name}: {what}. {tot.groups() if tot else '?'} (total, failed, skipped) {time.time()-t:.0f} s", *['\n      '+b for b in bad], flush=True)
