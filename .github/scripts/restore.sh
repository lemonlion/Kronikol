#!/usr/bin/env bash
# Restores a project, waiting for a version nuget.org does not list yet.
#
# The test projects take the newest release of each client (Version="4.*"), and the packages of one release reach nuget.org's lists
# one at a time. On 2026-12-28 AWSSDK.SQS 4.1.100.2 was listed at 19:47:55 and the AWSSDK.Core it asks for at 19:54:47, and for the
# seven minutes between no machine could restore it. NuGet also keeps a list it has read for half an hour, so a job that had read
# Core's at 19:48 still failed at 19:56 (NU1102, CI run 52357177211). A scaffold that pins a version of ours minutes old meets the
# same (4.21.0, 4.22.1).
#
# So where a version is not there, NuGet's own copies of the lists are dropped and the restore is tried again: at once, in case an
# old copy was all that was wrong, and then every two minutes, for ten. A job waits those ten once: five test projects ask for
# AWSSDK.Core, and ten minutes each would take theirs past its limit of an hour. Any other failure stands.
#
#   restore.sh <project or solution> [anything else dotnet restore takes]
set -euo pipefail

gave_up="${RUNNER_TEMP:?}/restore-gave-up"
waits="0 120 120 120 120 120"
[ ! -e "$gave_up" ] || waits=0
for wait in $waits none; do
  restored=yes
  said=$(dotnet restore "$@" 2>&1) || restored=no
  echo "$said"
  [ "$restored" = no ] || exit 0
  missing=$(grep -m 1 -oE 'NU110[123]: .*' <<< "$said") || exit 1
  [ "$wait" != none ] || { touch "$gave_up"; exit 1; }
  echo "::warning::$missing: not on nuget.org's lists yet, or not on the copy NuGet kept; trying again in $wait seconds"
  sleep "$wait"
  dotnet nuget locals http-cache --clear
done
