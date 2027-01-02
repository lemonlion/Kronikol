"""breaks-run.py SCRATCH LANES MODULE [name...]: the breaks that breaks-build.py has built, in LANES warm processes (Drive.cs), each first against the fact that should catch it.
MUT_HINTS names earlier outputs, separated by ;, whose "caught:" lines say which fact that is where the module's HINTS do not."""
import os,sys,re,subprocess,shutil,runpy,time,concurrent.futures as cf
sys.stdout.reconfigure(encoding='utf-8')
scratch,lanes,module,only=sys.argv[1],int(sys.argv[2]),sys.argv[3],sys.argv[4:]
here=os.path.dirname(os.path.abspath(__file__)); out=os.path.join(scratch,'out')
m=runpy.run_path(module); M=m['M']; H={}
for earlier in os.environ.get('MUT_HINTS','').split(';'):
    if earlier and os.path.exists(earlier):
        for line in open(earlier,encoding='utf-8',errors='replace'):
            f=re.match(r'^([a-z0-9-]+): caught: (?:Kronikol\.Tests\.)?((?:\w+\.)*\w+Tests\.\w+)',line)
            if f: H[f.group(1)]=f.group(2)
H.update(m.get('HINTS',{}))
for f in ('Drive.dll',): shutil.copy(os.path.join(here,'bin','Release','net10.0',f),out)
full=lambda c: c if '.' in c else 'Kronikol.Tests.History.'+c
todo=[(n,H.get(n,''),' '.join(dict.fromkeys(full(c) for c in classes.split()))) for n,classes,_ in M if not only or n in only]
# those with one hint together, so that a lane warms up few facts
todo.sort(key=lambda t:t[1]); parts=[[] for _ in range(lanes)]
groups={}
for t in todo: groups.setdefault(t[1],[]).append(t)
for g in sorted(groups.values(),key=len,reverse=True):
    if g[0][1]: min(parts,key=len).extend(g)
# those that nothing says what should catch last: each runs whole classes
for i,t in enumerate(groups.get('',[])): parts[i%lanes].append(t)
env={**os.environ,'KRONIKOL_HISTORY':'off','KRONIKOL_KEEP_RUNS':'off'}
def lane(i):
    work=os.path.join(scratch,f'work{i}.tsv'); open(work,'w',encoding='utf-8').write('\n'.join('\t'.join(t) for t in parts[i]))
    p=subprocess.Popen(['dotnet','exec','--runtimeconfig',os.path.join(out,'Kronikol.Tests.runtimeconfig.json'),'--depsfile',os.path.join(out,'Kronikol.Tests.deps.json'),os.path.join(out,'Drive.dll'),work],
        cwd=out,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8',errors='replace')
    for line in p.stdout: print(f'{line.rstrip()}' if not line.startswith(('--','!!')) else f'[{i}] {line.rstrip()}',flush=True)
    return p.wait()
t0=time.time()
with cf.ThreadPoolExecutor(lanes) as ex: codes=list(ex.map(lane,range(lanes)))
print(f'{len(todo)} breaks in {time.time()-t0:.0f} s, exits {codes}')
