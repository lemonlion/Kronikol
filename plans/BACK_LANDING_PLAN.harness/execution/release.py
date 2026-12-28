# release.py <worktree> <r1|r2|r3> <version> <previous version> <changelog file> [mutations]   fills a release's version in, everywhere, and checks nothing is left
import io,re,sys,subprocess,os,json
W,which,ver,prev,log=sys.argv[1:6]; muts=sys.argv[6] if len(sys.argv)>6 else ''
def rd(p): return io.open(os.path.join(W,p),encoding='utf-8',newline='').read()
def wr(p,s): io.open(os.path.join(W,p),'w',encoding='utf-8',newline='').write(s)
def sub1(p,a,b):
    s=rd(p); assert s.count(a)==1,(p,a,s.count(a)); wr(p,s.replace(a,b))
sub1('Directory.Build.props',f'<Version>{prev}</Version>',f'<Version>{ver}</Version>')
for p in ('.claude-plugin/marketplace.json','.claude-plugin/plugin.json'): sub1(p,f'"version": "{prev}"',f'"version": "{ver}"')
v=rd('templates/github-actions/kronikol-history/VERSION'); assert v.strip()==prev,v; wr('templates/github-actions/kronikol-history/VERSION',v.replace(prev,ver))
tok='@'+which.upper()+'@'
files=subprocess.run(['git','grep','-l','--untracked',tok,'--','src','tests'],cwd=W,capture_output=True,text=True).stdout.split()
for f in files: wr(f,rd(f).replace(tok,ver)); print('filled in',f)
entry=io.open(log,encoding='utf-8').read().replace(tok,ver).replace('@PREV@',prev).replace('@MUT@',muts)
assert '@' not in re.sub(r'\S+@\S+\.\S+','',entry),[l for l in entry.splitlines() if '@' in l]
c=rd('CHANGELOG.md'); nl='\r\n' if '\r\n' in c else '\n'; i=c.index('## ['); assert not c[i:].startswith('## [Unreleased]'),'an Unreleased section is open'
wr('CHANGELOG.md',c[:i]+entry.rstrip('\n').replace('\n',nl)+nl+nl+c[i:])
left=subprocess.run(['git','grep','-n','--untracked','-E','@(R[123]|PREV|MUT|R2[0-9])@','--','src','tests','CHANGELOG.md','plans/BACK_LANDING_PLAN.md','plans/PLANS_STATUS.md','.github'],cwd=W,capture_output=True,text=True).stdout
print('left over:\n'+left if left else 'no token left'); print(subprocess.run(['git','status','--short'],cwd=W,capture_output=True,text=True).stdout)
