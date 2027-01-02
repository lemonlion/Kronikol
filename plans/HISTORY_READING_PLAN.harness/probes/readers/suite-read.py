import re,sys,glob,os
sys.stdout.reconfigure(encoding='utf-8',errors='replace')
O=os.environ['S']+'/out/suite-'+sys.argv[1]+'/'
tot={}; fails=[]; bad=[]
for f in sorted(glob.glob(O+'*-*.txt')):
    t=open(f,encoding='utf-8',errors='replace').read(); n=os.path.basename(f)[:-4]; m=re.findall(r'Total: *(\d+).*?Errors: *(\d+), Failed: *(\d+), Skipped: *(\d+)',t)
    if not m: bad.append(n); continue
    a=[int(x) for x in m[-1]]; g=n.rsplit('-',1)[0]; s=tot.setdefault(g,[0,0,0,0,0]); s[0]+=1
    for i in range(4): s[i+1]+=a[i]
    fails+=[(n,l.strip()) for l in t.splitlines() if '[FAIL]' in l]
for g,s in tot.items(): print(f'{g:8} parts {s[0]:2}  total {s[1]:5}  errors {s[2]}  failed {s[3]:3}  skipped {s[4]}')
print('no total (still running, timed out or crashed):',', '.join(bad) or 'none')
for n,l in sorted(set(fails)): print('  ',n,l[:200])
