# hosts.sh <worktree> <version> <work folder of pack.sh> [noref]: the twelve shipped templates on the packages of the feed, each with a reference to an API, run three ways; prints the suite each recorded
export PYTHONIOENCODING=utf-8 PYTHONUTF8=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
W=$1; V=$2; S=$3; R=${4:-}; O=$S/hosts$R; H=$W/plans/SUITE_OF_A_RUN_PLAN.harness/hosts; rm -rf $O
python $H/setup.py $W/templates $O $V $R || exit 1
printf '<configuration><packageSources><clear /><add key="local" value="%s" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources><packageSourceMapping><packageSource key="local"><package pattern="Kronikol*" /></packageSource><packageSource key="nuget.org"><package pattern="*" /></packageSource></packageSourceMapping></configuration>\n' "$(cygpath -m $S/feed)" > $O/nuget.config
dotnet build $O/Shop.Api -nologo -v q -clp:ErrorsOnly -p:UseSharedCompilation=false > $O/api.log 2>&1; echo "the API $?"   # first, and by itself: the projects are built side by side
ls -d $O/Shop.Tests.* | xargs -P 3 -I{} sh -c 'dotnet build "{}" -nologo -v q -clp:ErrorsOnly -p:UseSharedCompilation=false > "{}/build.log" 2>&1; code=$?; echo "$(basename {}) build $code"'
grep -ho "Kronikol[A-Za-z0-9.]*/[0-9][^\"]*" $O/*/obj/project.assets.json | sort | uniq -c | awk '{print $2}' | sort -u | tr '\n' ' '; echo
for r in test exe vstest vsconsole; do echo "== $r"; python $H/matrix.py $O $O/$r.json $r 2>&1 | cut -c1-150; done
