#!/bin/bash
# Writes the two prototype patches from the worktree. Run from the repo root.
R1="src/Kronikol/Query/PayloadReader.cs src/Kronikol/Query/DrawnAssertions.cs src/Kronikol/Query/QueryCommand.Narrative.cs src/Kronikol/Query/QueryCommand.Search.cs src/Kronikol/Query/QueryCommand.NumberGrep.cs src/Kronikol/PlantUml/PlantUmlCreator.cs tests/Kronikol.Tests/Tool/DrawnAssertionsTests.cs"
R2="src/Kronikol.Extensions.Otlp/OtlpSpan.cs src/Kronikol/InternalFlow/FlowSpan.cs src/Kronikol/InternalFlow/RecordedFlow.cs src/Kronikol/Query/QueryCommand.Payloads.cs src/Kronikol/Query/QueryCommand.Trace.cs src/Kronikol/Query/QueryCommand.cs src/Kronikol/Query/QueryCommand.Spans.cs src/Kronikol/Query/ReportIndex.cs src/Kronikol/Query/ReportScanner.cs src/Kronikol/Query/ReportSizes.cs src/Kronikol/Query/VerbTable.cs src/Kronikol/Reports/ReportGenerator.cs"
git add -N $R1 $R2 2>/dev/null
git -c core.autocrlf=false diff -- $R1 > plans/DRAWN_FACTS_PLAN.harness/prototype/r1.patch
git -c core.autocrlf=false diff -- $R2 > plans/DRAWN_FACTS_PLAN.harness/prototype/r2.patch
git reset -q
wc -l plans/DRAWN_FACTS_PLAN.harness/prototype/r1.patch plans/DRAWN_FACTS_PLAN.harness/prototype/r2.patch
