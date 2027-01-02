import json,re,subprocess,sys,os,concurrent.futures as cf
S=sys.argv[1]   # holds tool-old/ and tool-r1/ (a built Kronikol.Tool each) and bp/<lane>/TestRunReport.krkl
lanes='reqnroll-in-memory lightbdd-in-memory bddfy-in-memory xunit-in-memory nunit-in-memory tunit-in-memory xunit-in-docker xunit-external-sut'.split()
env=dict(os.environ,KRONIKOL_HISTORY='off')
def q(tool,*a): 
    p=subprocess.run([f'{S}/tool-{tool}/Kronikol.Tool.exe',*a],capture_output=True,encoding='utf-8',env=env); return p.stdout,p.stderr,p.returncode
def steps(s):
    for x in (s.get('backgroundSteps') or [])+(s.get('steps') or s.get('subSteps') or []):
        yield x; yield from steps({'subSteps':x.get('subSteps') or []})
def lane(n):
    f=f'{S}/bp/{n}/TestRunReport.krkl'; out=f'{S}/bp/{n}.json'
    if not os.path.exists(out): q('r1','decode',f,'-o',out)
    d=json.load(open(out,encoding='utf-8')); scen=[s for x in d['features'] for s in x['scenarios']]
    drawn=[re.findall(r'^hnote across <<assertionNote>>[^\n]*\n(.)',p,re.M) for s in scen for p in s.get('diagrams') or []]
    marks=[m for x in drawn for m in x]; rows=sum(1 for s in scen for x in steps(s) if x.get('assertion'))
    c=lambda t,*a: q(t,'query','assertions',f,*a,'--count')[0].strip()
    return n,d['kronikolVersion'].split('+')[0],len(scen),len(marks),marks.count('✗'),rows,c('old'),c('r1'),c('old','--failed'),c('r1','--failed')
with cf.ThreadPoolExecutor(8) as ex: rows=list(ex.map(lane,lanes))
print(f'{"lane":20} {"version":8} {"scen":>5} {"drawn":>6} {"red":>4} {"rows":>5} {"old lists":>9} {"new lists":>9} {"old failed":>10} {"new failed":>10}')
for r in rows: print('{:20} {:8} {:>5} {:>6} {:>4} {:>5} {:>9} {:>9} {:>10} {:>10}'.format(*r))
