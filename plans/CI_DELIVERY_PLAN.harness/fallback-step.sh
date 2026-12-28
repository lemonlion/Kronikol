#!/usr/bin/env bash
# The pipeline step for the runs no logger can speak for (plan section 5.7): for each report this build wrote, the summary
# beside it, posted under the project's name. Prints nothing where there is nothing to post, so it cannot fail a step.
find "$BUILD_SOURCESDIRECTORY" -name Run.json -not -path '*/runs/*' | while IFS= read -r run; do
  grep -q "\"ado:$BUILD_BUILDID:" "$run" || continue            # a report an earlier build left in a kept workspace
  grep -q '"CiSummary.md"' "$run" || continue                   # this run wrote none: a file of that name is older than it
  folder=${run%/Run.json}; output=${folder%/*}                  # …/Shop.Tests/bin/Release/net10.0
  case $output in
    */artifacts/bin/*) project=${output#*/artifacts/bin/}; project=${project%%/*} ;;   # the SDK's artifacts layout
    */bin/*) project=${output%%/bin/*}; project=${project##*/} ;;
    *) project=${output##*/} ;;
  esac
  echo "##vso[task.addattachment type=Distributedtask.Core.Summary;name=Kronikol - $project ${output##*/}]$folder/CiSummary.md"
done
