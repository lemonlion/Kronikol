# pack.sh <worktree> <version> <work folder>: the twelve adapters and the tool, built in Release and packed into <work folder>/feed under a version nobody has published
W=$1; V=$2; S=$3; mkdir -p $S; cd $S; rm -rf feed; mkdir -p feed
python - "$W" <<'PY'
import json,os,sys
w=sys.argv[1]; here=os.getcwd()
names=['Kronikol','Kronikol.LightBDD.Core','Kronikol.ReqNRoll.Core','Kronikol.Extensions.Otlp','Kronikol.Tool']+['Kronikol.'+n for n in 'xUnit2 xUnit3 NUnit4 MSTest TUnit LightBDD.xUnit2 LightBDD.xUnit3 LightBDD.TUnit BDDfy.xUnit3 ReqNRoll.xUnit2 ReqNRoll.xUnit3 ReqNRoll.TUnit'.split()]
sln=[f for f in os.listdir(w) if f.startswith('Kronikol') and f.endswith(('.sln','.slnx'))][0]
json.dump({'solution':{'path':os.path.relpath(os.path.join(w,sln),here).replace('/','\\'),'projects':[f'src\\{n}\\{n}.csproj' for n in names]}},open('t4.slnf','w'),indent=1)
PY
dotnet build t4.slnf -c Release -nologo -v q -clp:ErrorsOnly -m:6 -p:Version=$V -p:PackageOutputPath="$(cygpath -m $S/feed)" -p:RunAnalyzers=false -p:UseSharedCompilation=false > pack.log 2>&1; echo "build $?"
dotnet pack "$W/src/Kronikol.Tool" -c Release --no-build -nologo -v q -p:Version=$V -o "$(cygpath -m $S/feed)" > pack-tool.log 2>&1 || cat pack-tool.log   # the one project whose build does not pack it
grep -E "error" pack.log | cut -c1-260 | sort -u | head; ls feed | grep -c "$V.nupkg"; ls feed | sed "s/.$V.nupkg//" | tr '\n' ' '
