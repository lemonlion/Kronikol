# upgrade.sh <worktree> <version after> <version before> <work folder of pack.sh>: the stories of two real test projects, before the upgrade on published packages and after it on the feed's
export PYTHONIOENCODING=utf-8 PYTHONUTF8=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
W=$1; V=$2; B=$3; S=$4; H=$W/plans/SUITE_OF_A_RUN_PLAN.harness/two-projects; E=$S/up-$B; rm -rf $E; mkdir -p $E; cp -r $H/src $E/src; cp -r $H/src $E/src-proto; cd $E
sed -i "s#\(Include=\"Kronikol.xUnit2\" Version=\"\)[^\"]*#\1$B#" src/*/*.csproj; sed -i "s#\(Include=\"Kronikol.xUnit2\" Version=\"\)[^\"]*#\1$V#" src-proto/*/*.csproj
printf '<configuration><packageSources><clear /><add key="local" value="%s" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>\n' "$(cygpath -m $S/feed)" > nuget.config
for d in src src-proto; do for p in Orders Payments; do dotnet build $d/$p.Api.Tests -nologo -v q -clp:ErrorsOnly -p:UseSharedCompilation=false > b-$d-$p.log 2>&1; echo "$d $p $?"; done; done
dotnet tool install Kronikol.Tool --version $B --tool-path before --configfile nuget.config > /dev/null; dotnet tool install Kronikol.Tool --version $V --tool-path after --configfile nuget.config > /dev/null; before/kronikol --version; after/kronikol --version
A=$(cygpath -m $E/after/kronikol.exe); K=$(cygpath -m $E/before/kronikol.exe)
(python $H/upgrade.py up1 $K src > up1.txt 2>&1; python $H/bridged.py up1 src-proto $A > bridged.txt 2>&1) &
(python $H/sequence.py s-ci ci default src > s-ci.txt 2>&1; python $H/mixed.py s-ci ci src-proto > mixed-ci.txt 2>&1) &
(python $H/sequence.py s-local local default src > s-local.txt 2>&1; python $H/mixed.py s-local local src-proto > mixed-local.txt 2>&1) &
(python $H/sequence.py p-ci ci default src-proto > p-ci.txt 2>&1; python $H/sequence.py p-local local default src-proto > p-local.txt 2>&1) &
wait; echo "done $(date +%H:%M:%S)"
