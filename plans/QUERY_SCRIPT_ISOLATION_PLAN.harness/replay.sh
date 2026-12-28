#!/bin/bash
# The script under real repositories' own build settings, in a container: replay.sh <list> <forms> <workers> <results>
# /sample holds the build files (read only), /tool the script in each form, /answer what it must print.
# Each repository is one commit deep, as a CI checkout is. The script is run from / with full paths, so a global.json that
# pins an SDK this container does not have does not decide the outcome.
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 MSBUILDDISABLENODEREUSE=1 NUGET_XMLDOC_MODE=skip
list=$1; forms=$2; workers=$3; export results=$4
: > "$results"
one() {
  folder=$1; project=$2; form=$3; at=/work/$form/$folder
  rm -rf "$at"; mkdir -p "$at"; cp -r "/sample/$folder/." "$at/"
  ( cd "$at" && git init -q . && git add -A && git -c user.name=x -c user.email=x@example.com commit -qm x && git remote add origin "https://github.com/${folder/__//}" ) >/dev/null 2>&1
  reports="$at/$project/bin/Debug/net10.0/Reports"; mkdir -p "$reports"
  cp "/tool/$form.cs" "$reports/query.cs"; [ "$form" = beside ] && cp /tool/beside.props "$reports/Directory.Build.props"
  ( cd "$at" && find . -path ./.git -prune -o -type f -print | sort ) > "/work/$form.$folder.before"
  start=$(date +%s)
  ( cd / && timeout -k 5 240 dotnet run --file "$reports/query.cs" -- --describe > "/work/$form.$folder.out" 2> "/work/$form.$folder.err" < /dev/null ); code=$?
  took=$(( $(date +%s) - start ))
  out="/work/$form.$folder.out"
  if [ $code = 0 ] && cmp -s "$out" /answer; then verdict=clean
  elif [ $code = 0 ] && tail -c "$(stat -c %s /answer)" "$out" | cmp -s - /answer; then verdict=polluted
  else verdict=failed; fi
  codes=$(head -c 400000 "$out" | grep -oE '(warning|error) +[A-Za-z]+[0-9]+' | sort | uniq -c | sort -rn | head -4 | awk '{printf "%s %s x%s, ", $2, $3, $1}')
  new=$( ( cd "$at" && find . -path ./.git -prune -o -type f -print | sort ) | comm -13 "/work/$form.$folder.before" - | wc -l )
  first=""; [ $verdict = failed ] && first=$( (cat "$out" "/work/$form.$folder.err") | grep -m1 -iE 'error|exception|not found|could not' | tr -d '\r\t' | cut -c1-230)
  printf '%s\t%s\t%s\t%s\t%ss\t%s\t%s\t%s\n' "$folder" "$form" "$verdict" "$code" "$took" "$codes" "$new" "$first" >> "$results"
  rm -rf "$at"
}
export -f one
while IFS=$'\t' read -r folder project only; do
  for form in $(echo "$forms" | tr , ' '); do
    [ "$form" = issue ] && [ "$only" != cpm ] && continue
    printf '%s\0%s\0%s\0' "$folder" "$project" "$form"
  done
done < "$list" | xargs -0 -n 3 -P "$workers" bash -c 'one "$@"' _
sort -o "$results" "$results"
