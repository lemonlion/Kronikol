#!/bin/bash
# The prototype's packages on Linux: what a run gets to dotnet test's output, with the variables an Azure agent sets.
set -u; mkdir -p /work/agenttemp; cp -r /src/. /work/; cd /work
echo '{ "sdk": { "version": "10.0.100", "rollForward": "latestFeature" } }' > global.json
echo '{ "sdk": { "version": "10.0.100", "rollForward": "latestFeature" }, "test": { "runner": "Microsoft.Testing.Platform" } }' > kx3m/global.json
echo '<configuration><packageSources><clear /><add key="proto" value="/work/feed" /><add key="nuget" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>' > nuget.config
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 PROBE_SUMMARY=1 PROBE_UPLOAD=1
echo "$(. /etc/os-release; echo $PRETTY_NAME), .NET SDK $(dotnet --version), default verbosity"
for p in kx2 kx3 knu kms kx3m; do (cd $p && dotnet build -c Release -v q -nologo > ../$p.build 2>&1 || { echo "$p did not build"; grep -m3 error ../$p.build; })
  for f in 1 0; do (cd $p && env TF_BUILD=True BUILD_BUILDID=5000 SYSTEM_TEAMPROJECT=Shop AGENT_TEMPDIRECTORY=/work/agenttemp PROBE_FAIL=$f dotnet test -c Release --no-build > ../$p.$f.out 2>&1 < /dev/null; e=$?
    printf '%-5s %s exit=%s | section %s, upload %s, pointer %s\n' $p "$([ $f = 1 ] && echo red || echo green)" $e "$(grep -c '##vso\[task.addattachment' ../$p.$f.out)" "$(grep -c '##vso\[artifact.upload' ../$p.$f.out)" "$(grep -c 'Kronikol: reports written' ../$p.$f.out)"); done
  (cd $p && env GITHUB_ACTIONS=true GITHUB_RUN_ID=77 GITHUB_REPOSITORY=acme/shop GITHUB_SERVER_URL=https://github.com GITHUB_WORKSPACE=/work GITHUB_STEP_SUMMARY=/tmp/s GITHUB_OUTPUT=/tmp/o PROBE_FAIL=1 dotnet test -c Release --no-build > ../$p.gh.out 2>&1 < /dev/null; printf '%-5s red, GitHub | ::notice at the start of a line %s\n' $p "$(grep -c '^ *::notice ' ../$p.gh.out)"); done
grep -h '##vso' kx3.1.out; ls /work/agenttemp | wc -l; ls /tmp | grep -c kronikol-run-end
