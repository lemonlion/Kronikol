#!/bin/bash
# The replay's failures again, on the repositories themselves: clones.sh <list> <workers> <results>
# A replay holds only a repository's build files, so a failure there can be the sample's. Each one is cloned here, one commit
# deep, run in the three forms, and deleted.
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 MSBUILDDISABLENODEREUSE=1 NUGET_XMLDOC_MODE=skip GIT_TERMINAL_PROMPT=0
list=$1; workers=$2; export results=$3; : > "$results"
one() {
  folder=$1; project=$2; at=/work/clone/$folder; rm -rf "$at"
  if ! timeout 200 git clone -q --depth 1 "https://github.com/${folder/__//}" "$at" 2> /dev/null; then printf '%s\tnow\tnot cloned\t\t\t\t0\t\n' "$folder" >> "$results"; rm -rf "$at"; return; fi
  for form in now issue beside; do
    reports="$at/$project/bin/Debug/net10.0/Reports"; mkdir -p "$reports"; cp "/tool/$form.cs" "$reports/query.cs"
    [ $form = beside ] && cp /tool/beside.props "$reports/Directory.Build.props"
    ( cd "$at" && find . -path ./.git -prune -o -type f -print | sort ) > "/work/$folder.before"; o=/work/$folder.$form
    ( cd / && timeout -k 5 240 dotnet run --file "$reports/query.cs" -- --describe > "$o.out" 2> "$o.err" < /dev/null ); code=$?
    if [ $code = 0 ] && cmp -s "$o.out" /answer; then verdict=clean
    elif [ $code = 0 ] && tail -c "$(stat -c %s /answer)" "$o.out" | cmp -s - /answer; then verdict=polluted
    else verdict=failed; fi
    codes=$(head -c 400000 "$o.out" | grep -oE '(warning|error) +[A-Za-z]+[0-9]+' | sort | uniq -c | sort -rn | head -4 | awk '{printf "%s %s x%s, ", $2, $3, $1}')
    new=$( ( cd "$at" && find . -path ./.git -prune -o -type f -print | sort ) | comm -13 "/work/$folder.before" - | wc -l )
    first=$( (cat "$o.out" "$o.err") | grep -v WSL | grep -m1 -iE ': error|exception|not found|could not|: warning' | tr -d '\r\t' | cut -c1-260); [ $verdict = clean ] && first=""
    printf '%s\t%s\t%s\t%s\t\t%s\t%s\t%s\n' "$folder" $form $verdict $code "$codes" "$new" "$first" >> "$results"
    ( cd "$at" && git clean -xfdq )
  done
  rm -rf "$at"
}
export -f one
while IFS=$'\t' read -r folder project rest; do printf '%s\0%s\0' "$folder" "$project"; done < "$list" | xargs -0 -n 2 -P "$workers" bash -c 'one "$@"' _
sort -o "$results" "$results"
