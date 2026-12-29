#!/bin/bash
# tpl_check.sh <tree> <empty folder>: what ci.yml's "Template Scaffolds Build & Pack" does to the twelve templates, in four lanes, with a template hive of its own so that the machine's `dotnet new` list is not touched.
tree=$1; out=$2; hive=$out/hive; mkdir -p "$out/pkg" "$out/smoke" "$out/log"; cd "$out" || exit 1
dotnet pack "$tree/templates/Kronikol.Templates.csproj" -c Release -o "$out/pkg" -v q -nologo > "$out/log/pack.log" 2>&1 || { tail -5 "$out/log/pack.log"; exit 1; }
pkg=$(ls "$out"/pkg/Kronikol.Templates.*.nupkg | head -1); echo "packed $(basename "$pkg")"
dotnet new install "$pkg" --debug:custom-hive "$hive" > "$out/log/install.log" 2>&1 || { tail -5 "$out/log/install.log"; exit 1; }
names=$(cd "$tree/templates" && ls -d kronikol-*/ | tr -d /)
for t in $names; do dotnet new "$t" -n ScaffoldSmoke -o "$out/smoke/$t" --debug:custom-hive "$hive" --no-update-check > "$out/log/$t.new.log" 2>&1 || echo "$t: NOT CREATED $(tail -2 "$out/log/$t.new.log")"; done
one() { t=$1; d="$out/smoke/$t"; l="$out/log/$t.log"
  dotnet build "$d" -c Release -m:1 -v q -nologo -clp:ErrorsOnly > "$l" 2>&1 || { echo "$t: BUILD FAILED"; grep -m3 error "$l" | cut -c1-300; return; }
  pin=$(grep -oE 'Include="Kronikol[^"]*" Version="[^"]*"' "$d"/*.csproj | head -1)
  case "$t" in *tunit*) dotnet run --project "$d" -c Release --no-build > "$l" 2>&1;; *) dotnet test "$d" -c Release --no-build -- RunConfiguration.TreatNoTestsAsError=true > "$l" 2>&1;; esac
  echo "$t: exit $?, $pin, $(grep -aiE 'Passed!|Failed!|total:|succeeded:|Test run summary' "$l" | tr -s ' \r\n' ' ' | cut -c1-160)"; }
export -f one; export out
printf '%s\n' $names | xargs -P 4 -I{} bash -c 'one {}'
