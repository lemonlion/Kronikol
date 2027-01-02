# sync.py <tree>: copies the tree's Kronikol and Kronikol.Tool sources into full/, files that differ only
import sys,os,filecmp,shutil
S=os.environ['S']+'/'; tree=sys.argv[1]; n=0
for proj in ('Kronikol','Kronikol.Tool'):
    src,dst=S+tree+'/src/'+proj,S+'full/src/'+proj; have=set()
    for root,dirs,files in os.walk(src):
        dirs[:]=[d for d in dirs if d not in('bin','obj')]
        for f in files:
            a=os.path.join(root,f); rel=os.path.relpath(a,src); b=os.path.join(dst,rel); have.add(rel.lower())
            if not os.path.exists(b) or not filecmp.cmp(a,b,shallow=False):
                os.makedirs(os.path.dirname(b),exist_ok=True); shutil.copyfile(a,b); n+=1; print('copied',proj,rel)
    for root,dirs,files in os.walk(dst):
        dirs[:]=[d for d in dirs if d not in('bin','obj')]
        for f in files:
            rel=os.path.relpath(os.path.join(root,f),dst)
            if rel.lower() not in have and f.endswith('.cs'): os.remove(os.path.join(root,f)); print('removed',proj,rel)
print(n,'copied')
