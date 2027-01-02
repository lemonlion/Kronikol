"""mutate.py <worktree> <tag> <mutants.py> <lanes> <class>... : each break is compiled from a copy, so the tree is never touched, and run in a lane's own folder.
A break whose facts all pass has SURVIVED; one that does not compile says so. First each lane runs its facts unbroken."""
import glob,os,re,runpy,shutil,subprocess,sys,queue,threading,time
sys.stdout.reconfigure(encoding='utf-8')
W,tag,spec,lanes=sys.argv[1],sys.argv[2],sys.argv[3],int(sys.argv[4]); classes=sys.argv[5:]
HERE=os.path.dirname(os.path.abspath(__file__)).replace('\\','/'); root=f'{W}/src/Kronikol'; D=f'{W}/tests/Kronikol.Tests/bin/Debug'
M=runpy.run_path(spec)['MUTANTS']; CSC=sorted(glob.glob('C:/Program Files/dotnet/sdk/10.0.*/Roslyn/bincore/csc.dll'))[-1]
base=open(f'{HERE}/core-{tag}.cur.rsp',encoding='utf-8').read().splitlines(); env=dict(os.environ,KRONIKOL_HISTORY='off',KRONIKOL_KEEP_RUNS='off')
work=queue.Queue(); [work.put(m) for m in M]; out={}; lock=threading.Lock()
def run(lab):
    p=subprocess.run([f'{lab}/Kronikol.Tests.exe',*[a for c in classes for a in ('-class',c)],'-maxThreads','3'],cwd=lab,capture_output=True,encoding='utf-8',errors='replace',env=env)
    total=re.search(r'Total: (\d+), Errors: (\d+), Failed: (\d+)',p.stdout); fails=sorted({re.sub(r'\(.*','',l.strip().split(' [FAIL]')[0]).split('.')[-1] for l in p.stdout.splitlines() if '[FAIL]' in l})
    return (int(total[1]),int(total[3])) if total else (0,0),fails
def lane(n):
    lab=f'{D}/lab-mut{tag}{n}'; src=f'{D}/lab-{tag}'
    subprocess.run(['robocopy',src.replace('/','\\'),lab.replace('/','\\'),'/MIR','/XD','Reports','/MT:8','/NFL','/NDL','/NJH','/NJS','/NP'],stdout=subprocess.DEVNULL)
    (t,f),_=run(lab)
    with lock: print(f'lane {n}: unbroken {t} run, {f} failed',flush=True)
    if f or not t: return
    while True:
        try: name,file,old,new=work.get_nowait()
        except queue.Empty: break
        path=f'{root}/{file}'; text=open(path,encoding='utf-8',newline='').read()
        if text.count(old)!=1: r=f'NOT APPLIED ({text.count(old)} places)'
        else:
            d=f'{root}/obj/mut-{tag}{n}'; os.makedirs(d,exist_ok=True); copy=f'{d}/{os.path.basename(file)}'; open(copy,'w',encoding='utf-8',newline='').write(text.replace(old,new))
            rel=file.replace('/','\\').lower(); lines=[f'"{copy}"' if l.strip('"').lower()==rel else re.sub(f'fast-{tag}/',f'mut-{tag}{n}/',l) if re.match(r'^/(out|pdb):',l) else l for l in base]
            rsp=f'{HERE}/mut-{tag}{n}.rsp'; open(rsp,'w',encoding='utf-8').write('\n'.join(lines))
            p=subprocess.run(['dotnet','exec',CSC,'/noconfig',f'/shared:k206-{tag}','/keepalive:900','/skipanalyzers+','@'+rsp],cwd=root,capture_output=True,encoding='utf-8',errors='replace')
            if p.returncode: r='DOES NOT COMPILE '+next((l for l in p.stdout.splitlines() if ' error ' in l),'')[-160:]
            else:
                shutil.copy2(f'{d}/Kronikol.dll',lab); (t2,f2),fails=run(lab); r=f'caught by {f2}: {", ".join(fails)[:150]}' if f2 else f'SURVIVED ({t2} run)'
        with lock: out[name]=r; print(f'{name}: {r}',flush=True)
    shutil.rmtree(lab,ignore_errors=True)
T=[threading.Thread(target=lane,args=(i,)) for i in range(lanes)]; [t.start() for t in T]; [t.join() for t in T]
print(f'{len(out)} of {len(M)} breaks run, {sum(v.startswith("caught") for v in out.values())} caught')
