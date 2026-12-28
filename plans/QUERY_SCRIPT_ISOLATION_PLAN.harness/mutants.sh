#!/bin/bash
# Builds what mutants.py wrote and asks each mutant's facts about it, two mutants at a time: mutants.sh <worktree> <scratch> [M1 M2 ...]
# The worktree's source and its test output are left as they are: the mutated Kronikol.dll goes into a copy of that output.
tree=$1; out=$2; shift 2; cd "$tree" || exit 1; here=$(cd "$(dirname "$0")" && pwd)
python -I "$(cygpath -m "$here")/mutants.py" "$(cygpath -m "$tree")" "$(cygpath -m "$out")/src" || exit 1
bin=tests/Kronikol.Tests/bin/Debug/mutants
if [ -z "$KEEP" ]; then
  dotnet build src/Kronikol/Kronikol.csproj -c Debug -f net10.0 --no-dependencies --no-restore -p:GeneratePackageOnBuild=false -p:IntermediateOutputPath=obj/mutants/ \
    "-p:OutDir=$(cygpath -m "$out")/bin/" "-p:CustomBeforeMicrosoftCommonTargets=$(cygpath -m "$out")/src/mutants.targets" -nologo -v q -clp:ErrorsOnly | grep -E 'error|Elapsed'
  [ -f "$out/bin/Kronikol.dll" ] || { echo 'the mutants do not build'; exit 1; }
  rm -rf "$bin"; mkdir -p "$bin"; tar -C tests/Kronikol.Tests/bin/Debug/net10.0 --exclude=./Reports -cf - . | tar -C "$bin" -xf -; cp "$out/bin/Kronikol.dll" "$bin/"
fi
N=Kronikol.Tests; Q=$N.Reports.QueryScriptTests; E=$N.Tool.QueryScriptEndToEndTests
beside=(); for m in Beside_it_a_run_writes_the_file_that_keeps_the_repository_out In_a_filesystems_root_it_looks_for_nothing_above_itself The_next_run_does_not_touch_it A_Directory_Build_props_that_is_there_is_left_as_it_is In_a_folder_where_a_repository_keeps_build_files_it_is_not_written \
  A_folder_that_cannot_be_listed_takes_none_and_stops_nothing It_is_written_whole_or_not_at_all What_a_stopped_run_left_does_not_keep_the_next_one_from_writing_it Runs_that_write_it_at_the_same_time_leave_one_and_fail_none A_write_that_fails_leaves_nothing_behind It_is_written_only_with_a_query_cs \
  The_next_run_writes_query_cs_again_only_where_its_text_would_change Its_own_earlier_query_cs_is_replaced It_keeps_a_repositorys_build_settings_out; do beside+=(-method "$Q.$m"); done
facts() { case $1 in
  M0) printf '%s\n' -method "$Q.*" -method "$N.Reports.Merge.MergeWritesTheRunOutputsTests.*" -method "$N.Reports.CiArtifactPublisherTests.*" -method "$N.Reports.RunRotationTests.*" -method $E.A_repositorys_strict_build_settings_do_not_reach_it \
    -method $E.Two_feeds_under_central_versions_do_not_print_into_a_first_runs_answer -method $E.Whatever_else_is_built_there_gets_what_the_repository_gives_it -method $E.In_a_folder_named_with_an_escaped_space_a_project_there_gets_it_too;;
  none|M1|M4|M8|M9|M10|M14|M16|M17|M18|M19|M20|M22|M23|M24|M32) printf '%s\n' "${beside[@]}";;
  M2|M21|M29) printf '%s\n' -class $N.Reports.Merge.MergeWritesTheRunOutputsTests;;
  M28) printf '%s\n' -method $Q.In_a_filesystems_root_it_looks_for_nothing_above_itself;;
  M3|M7|M15|M33) printf '%s\n' -method $E.A_repositorys_strict_build_settings_do_not_reach_it;;
  M5|M6|M25|M26|M27|M31) printf '%s\n' -method $E.Whatever_else_is_built_there_gets_what_the_repository_gives_it;;
  M30) printf '%s\n' -method $E.In_a_folder_named_with_an_escaped_space_a_project_there_gets_it_too;;
  M11) printf '%s\n' -method $E.Two_feeds_under_central_versions_do_not_print_into_a_first_runs_answer;;
  M12|M13) printf '%s\n' -class $N.Reports.CiArtifactPublisherTests;; esac; }
one() { mapfile -t list < <(facts $1); log=$out/$1.txt
  ( cd "$bin" && KRONIKOL_MUTANT=$1 KRONIKOL_HISTORY=off KRONIKOL_KEEP_RUNS=off ./Kronikol.Tests.exe -maxThreads 2 "${list[@]}" > "$log" 2>&1 )
  [ $1 = M0 ] && { grep -hE '\[FAIL\]' "$log" | sed 's/^ *Kronikol.Tests.//' | cut -c1-200 | sort -u > "$out/M0.failed"; echo "M0: $(wc -l < "$out/M0.failed") cases fail of $(grep -oE 'Total: [0-9]+' "$log")"; return; }
  total=$(grep -oE 'Total: [0-9]+' "$log" | grep -oE '[0-9]+'); failed=$(grep -E '\[FAIL\]' "$log" | sed -E 's/^ *Kronikol\.Tests\.([A-Za-z]+\.)+([A-Za-z_0-9]+).*/\2/' | sort -u | tr '\n' ' ')
  echo "$1: ${failed:+caught by $failed}${failed:-SURVIVED} (${total:-0} facts)" | sed -E 's/^(M?[a-z0-9]+): caught by (.*[^ ]) +\2 +/\1: caught by \2 /'; }
for m in ${@:-none M0 M1 M2 M3 M4 M5 M6 M7 M8 M9 M10 M11 M12 M13 M14 M15 M16 M17 M18 M19 M20 M21 M22 M23 M24 M25 M26 M27 M28 M29 M30 M31 M32 M33}; do
  while [ "$(jobs -rp | wc -l)" -ge "${LANES:-2}" ]; do wait -n; done; one $m & done; wait
