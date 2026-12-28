# Where a merged CI summary takes its pictures. server.ps1 <Kronikol.dll of the new build> <Kronikol.dll of 5.37.0> <the new tool's dll> <the 5.37.0 tool's dll> <empty folder>
param([string]$New, [string]$Old, [string]$NewTool, [string]$OldTool, [string]$Out)
[void](New-Item -ItemType Directory -Force $Out)
$write = {
  param($Dll, $probes, $out, $name, $server)
  . "$probes\library.ps1"
  Add-Call "$name-1" 'Caller' 'Orders' 'POST' "http://orders/$name" "{`"card`":`"$name`"}" 0
  $o = New-Options "$out\$name"; $o.GenerateHistoryFragment = $false; $o.WriteCiSummary = $true; $o.WriteRunSummaryToConsole = $false
  if ($null -ne $server) { $o.PlantUmlServerBaseUrl = $server }
  $was = [Console]::Out; [Console]::SetOut([IO.TextWriter]::Null)
  try { Write-Run (New-Feature "Orders $name" @(New-Scenario "$name-1" "places $name")) $o } finally { [Console]::SetOut($was) }
}
# each shard in a process of its own, as a runner is; side by side
$shards = @(@('a', $New, 'https://plantuml.corp.example'), @('b', $New, 'https://plantuml.corp.example'), @('other', $New, 'https://two.corp.example'), @('default', $New, $null), @('empty', $New, ''), @('old', $Old, 'https://plantuml.corp.example'))
$jobs = $shards | ForEach-Object { Start-Job -ScriptBlock $write -ArgumentList $_[1], $PSScriptRoot, $Out, $_[0], $_[2] }
$jobs | Wait-Job | Receive-Job; $jobs | Remove-Job
function Pictures($file) { $m = [regex]::Matches((Get-Content $file -Raw), '!\[diagram\]\((https?://[^/)]*)'); $n = ([regex]::Matches((Get-Content $file -Raw), '```plantuml')).Count; "$($m.Count) pictures$(if ($m.Count) { ' from ' + (($m | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique) -join ', ') }), $n sources" }
"each run's own summary:"; foreach ($s in $shards) { "  $($s[0]): $(Pictures "$Out\$($s[0])\CiSummary.md")" }
function Merge($what, $tool, $names) {
  $to = "$Out\m-$([Guid]::NewGuid().ToString('N').Substring(0, 6))"
  $said = & dotnet $tool merge @($names | ForEach-Object { if ($_ -match '\\') { $_ } else { "$Out\$_\TestRunReport.json" } }) -o "$to\TestRunReport.html" --ci-summary 2>&1 | ForEach-Object { "$_" } | Where-Object { $_ -match 'WARNING|PlantUML' }
  Write-Host "$what (exit $LASTEXITCODE): $(Pictures "$to\CiSummary.md")"; $said | ForEach-Object { Write-Host "  $_" }
  $in = Select-String -Path "$to\CiSummary.md" -Pattern 'without pictures' | ForEach-Object { Write-Host "  in the summary: $($_.Line)" }
  "$to\TestRunReport.json" }
"merged:"
[void](Merge 'a + b, by 5.37.0' $OldTool @('a', 'b'))
$ab = Merge 'a + b' $NewTool @('a', 'b')
[void](Merge '(a + b) + a third of that server' $NewTool @($ab, 'b'))
[void](Merge 'a + other' $NewTool @('a', 'other'))
[void](Merge 'default alone' $NewTool @('default'))
[void](Merge 'a + default' $NewTool @('a', 'default'))
[void](Merge 'empty alone' $NewTool @('empty'))
[void](Merge 'old alone' $NewTool @('old'))
[void](Merge 'a + old' $NewTool @('a', 'old'))
"a shard of the new build under 5.37.0's query:"; & dotnet $OldTool query summary "$Out\a\TestRunReport.json" 2>&1 | Select-Object -First 3 | ForEach-Object { "  $_" -replace [regex]::Escape($Out), '<out>' }
