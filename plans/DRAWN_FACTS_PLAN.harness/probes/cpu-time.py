import ctypes,subprocess,sys,time
from ctypes import wintypes
k=ctypes.windll.kernel32
def cpu(cmd):
    p=subprocess.Popen(cmd,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL); p.wait()
    c,e,kt,ut=(wintypes.FILETIME() for _ in range(4))
    k.GetProcessTimes(wintypes.HANDLE(int(p._handle)),*(ctypes.byref(x) for x in (c,e,kt,ut)))
    f=lambda x:((x.dwHighDateTime<<32)+x.dwLowDateTime)/1e7
    return round(f(kt)+f(ut),2)
S=sys.argv[1]; base=sys.argv[2]; reps=int(sys.argv[3]); new=S+'/tool-r1/Kronikol.Tool.exe'
cmds={'summary (scan only)':['summary',base],
 'grep, without assertions':['grep',base,'zzqq','--in','bodies,uris,steps,names,errors'],
 'grep, defaults':['grep',base,'zzqq'],
 'assertions --count':['assertions',base,'--count']}
res={n:[] for n in cmds}
for i in range(reps):
    for n,c in cmds.items(): res[n].append(cpu([new,'query',*c]))
for n,r in res.items(): print(f'{n:28} cpu min {min(r):6.2f} s of {r}',flush=True)
