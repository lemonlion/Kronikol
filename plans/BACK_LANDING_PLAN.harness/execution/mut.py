# mut.py <file of mutations.py> <dir with a test build> <name>...   one rule at a time taken out of the page's scripts, put into the library with
# swap.ps1 (no compile), and the facts that should notice are run on it. CHROMIUM_ONLY=1 skips the Firefox and WebKit rows.
import subprocess, sys, os, shutil, re, time, importlib.util, io
S=os.environ['KRONIKOL_235'].rstrip('/')+'/'; SRC=os.environ.get('MUT_SRC') or S+'exec/src-r1/'
spec=importlib.util.spec_from_file_location('m',sys.argv[1]); mod=importlib.util.module_from_spec(spec); spec.loader.exec_module(mod)
D=sys.argv[2].rstrip('/')+'/'; names=sys.argv[3:] or list(mod.M)
env=dict(os.environ, KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off')
if os.environ.get('CHROMIUM_ONLY'): env['PLAYWRIGHT_BROWSERS_PATH']=S+'only-chromium'
for name in names:
    what,f,pairs,facts=mod.M[name]; w=S+'exec/mut-'+name; shutil.rmtree(w,ignore_errors=True); os.makedirs(w)
    for x in os.listdir(SRC):
        if x.endswith(('.js','.css')): shutil.copy(SRC+x,w)
    s=io.open(w+'/'+f,encoding='utf-8',newline='').read(); bad=False
    for a,b in pairs:
        if s.count(a)!=1: print(f'{name}: the text is there {s.count(a)} times: {a[:70]}',flush=True); bad=True; break
        s=s.replace(a,b)
    if bad: continue
    io.open(w+'/'+f,'w',encoding='utf-8',newline='').write(s)
    r=subprocess.run(['pwsh','-NoProfile','-File',S+'exec/swap.ps1','-Dll',S+'exec/pkg/k/lib/net10.0/Kronikol.dll','-Out',D+'Kronikol.dll','-Src',w],capture_output=True,text=True)
    if 'swapped' not in r.stdout: print(name,'swap failed',r.stdout[-300:],r.stderr[-300:],flush=True); continue
    t=time.time(); cmd=[D+'Kronikol.Tests.EndToEnd.exe','-noLogo','-noColor','-reporter','verbose','-parallel','none']
    for x in facts: cmd+=['-method','Kronikol.Tests.EndToEnd.'+x]
    out=subprocess.run(cmd,cwd=D,env=env,capture_output=True,text=True,encoding='utf-8',errors='replace').stdout
    os.makedirs(S+'out/exec/mut',exist_ok=True); open(S+'out/exec/mut/'+name+'.txt','w',encoding='utf-8').write(out); shutil.rmtree(w,ignore_errors=True)
    tot=re.search(r'Total: (\d+).*?Failed: (\d+), Skipped: (\d+)',out)
    if 'threw in InitializeAsync' in out or 'DirectoryNotFoundException' in out or not tot: print(f'INVALID  {name}: nothing was tried\n'+out[-500:],flush=True); continue
    red=[re.sub(r'.*EndToEnd\.\w+\.','',l).replace(' [FAIL]','').strip() for l in out.splitlines() if '[FAIL]' in l]
    why=[re.sub(r'\s+',' ',l).strip()[:90] for l in out.splitlines() if re.search(r'Actual:|Exception',l)]
    print(f"{'CAUGHT  ' if red else 'SURVIVED'} {name}: {what}. {tot.groups()} (total, failed, skipped) {time.time()-t:.0f} s", *['\n      '+re.sub(r'^(R\d+)_\w+',r'\1',z)[:110]+'  '+(why[i] if i<len(why) else '') for i,z in enumerate(red)], flush=True)
