#!/usr/bin/env bash
# edges.sh <work-folder>  : the logger under the awkward ways a run is started, on the projects make.sh built (SDK 10, "old").
# One line per case: the exit code, whether the end of the run was reached, and whether the logger's line arrived.
set -u; W=$1; export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 TF_BUILD=True PROBE_FAIL=1; O="$W/edges-$(date +%H%M%S)"; mkdir -p "$O" "$W/clean" "$W/two" "$W/after"
c() { l=$1 d=$2; shift 2; ( cd "$W/$d" && PROBE_MARKER="$O/$l.m" "$@" > "$O/$l.txt" 2>&1 < /dev/null; e=$?; printf '%-34s exit %s, run-end reached %s time(s), delivered %s time(s)%s\n' "$l" $e "$(cat "$O/$l.m" 2>/dev/null | wc -l)" "$(grep -c '^##vso.*delivered' "$O/$l.txt")" "$(grep -m1 -o 'Could not find a test logger[^.]*\|after-target [^ ]*\|Testing with VSTest target is no longer supported[^.]*' "$O/$l.txt" | sed 's/^/: /')" ); }
sed 's/"x3"/"clean"/g' "$W/x3/T.cs" > "$W/clean/T.cs"; cp "$W/x3/x3.csproj" "$W/clean/clean.csproj"
sed 's/"nu"/"two"/g' "$W/nu/T.cs" > "$W/two/T.cs"; sed 's#<TargetFramework>net10.0</TargetFramework>#<TargetFrameworks>net10.0;net9.0</TargetFrameworks>#' "$W/nu/nu.csproj" > "$W/two/two.csproj"
sed 's/"x3"/"after"/g' "$W/x3/T.cs" > "$W/after/T.cs"; cp "$W/x3/x3.csproj" "$W/after/after.csproj"
echo '<Project><Target Name="AfterVSTest" AfterTargets="VSTest"><Message Importance="high" Text="##vso[task.debug]after-target ran" /></Target></Project>' > "$W/after/Directory.Build.targets"
echo '<Solution><Project Path="x3/x3.csproj" /><Project Path="nu/nu.csproj" /><Project Path="ms/ms.csproj" /></Solution>' > "$W/three.slnx"
echo '<RunSettings><LoggerRunSettings><Loggers><Logger friendlyName="trx" enabled="True" /></Loggers></LoggerRunSettings></RunSettings>' > "$W/x3/logger.runsettings"
echo '<RunSettings><RunConfiguration><EnvironmentVariables><SHOP_URL>x</SHOP_URL></EnvironmentVariables></RunConfiguration></RunSettings>' > "$W/x3/env.runsettings"
echo '<RunSettings><RunConfiguration><TestAdapterLoadingStrategy>Explicit</TestAdapterLoadingStrategy><TestAdaptersPaths>.</TestAdaptersPaths></RunConfiguration></RunSettings>' > "$W/x3/explicit.runsettings"
export ProbeLogger=true; T="dotnet test -c Release"
( c first-build-and-test clean $T; c two-target-frameworks two $T ) & ( c solution-of-three . $T three.slnx --no-build; c verbosity-quiet x3 $T --no-build -v q ) & ( c terminal-logger-on x3 $T --no-build --tl:on; c blame-hang x3 $T --no-build --blame-hang --blame-hang-timeout 60s ) & wait
( c trx-with-a-file-name x3 $T --no-build --logger "trx;LogFileName=named.trx" --results-directory "$O/trx"; c settings-with-a-logger x3 $T --no-build --settings logger.runsettings ) & ( c settings-with-variables nu $T --no-build --settings ../x3/env.runsettings; c dll-without-its-project x3 dotnet test bin/Release/net10.0/x3.dll ) & ( c dll-and-logger-kronikol x3 dotnet test bin/Release/net10.0/x3.dll --logger kronikol; c explicit-adapter-loading x3 $T --no-build --settings explicit.runsettings ) & wait
echo "named.trx written: $(ls "$O/trx" 2>/dev/null | grep -c named.trx)"
( export ProbeLogger=; c a-logger-that-is-not-there x2 $T --no-build --logger nobody; c after-target-tests-fail after $T ) & ( export ProbeLogger= PROBE_FAIL=0; sleep 45; c after-target-tests-pass after $T ) & wait
