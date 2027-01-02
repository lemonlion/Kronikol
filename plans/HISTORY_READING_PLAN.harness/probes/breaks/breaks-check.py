"""breaks-check.py TREE MODULE: applies the breaks one after the other, as the build does, and says which anchor an earlier one took away."""
import runpy,sys,io,os
sys.stdout.reconfigure(encoding='utf-8')
M=runpy.run_path(sys.argv[2])['M']; T={}; bad=0
for name,_,edits in M:
    for f,k,a,b in edits:
        p=os.path.join(sys.argv[1],f)
        if p not in T: T[p]=io.open(p,encoding='utf-8',newline='').read().replace('\r\n','\n')
        if T[p].count(a)!=1: bad+=1; print(name,f.split('/')[-1],T[p].count(a),repr(a[:110])); continue
        on=f'ON("{name}")'
        T[p]=T[p].replace(a,{'e':lambda:f'({on} ? ({b}) : ({a}))','s':lambda:f'if ({on}) {{ {b} }} else {{ {a} }}','r':lambda:b.replace('{M}',on)}[k]())
print(len(M),'breaks,',bad,'taken away')
