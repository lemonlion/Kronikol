# The cases that broke the first design. cases.ps1 <Kronikol.dll that writes the shards> <tool to merge with, its command line split by |> <empty folder> [case...]
param([string]$Dll, [string]$Tool, [string]$Out, [string[]]$Only)
. "$PSScriptRoot\library.ps1"
[void](New-Item -ItemType Directory -Force $Out); Set-Location $Out
$t = $Tool.Split('|')
function Merge([string[]]$a) { $all = @($t | Select-Object -Skip 1) + 'merge' + $a; $o = & $t[0] @all 2>&1 | ForEach-Object { "$_" } | Where-Object { $_ -notmatch '^\s\s|^skipped|^Merging|^Wrote|^Kronikol:|^\s*$|^##|^\*\*|^<|^- |^```|^dotnet|^kronikol' }; "   exit $LASTEXITCODE"; $o | ForEach-Object { "   $_".Substring(0, [Math]::Min(230, "   $_".Length)) } }
function Case($n, $what, $do) { if ($Only -and $n -notin $Only) { return }; "== $n : $what"; [Kronikol.Tracking.RequestResponseLogger]::Clear(); & $do }
function Quiet($do) { $was = [Console]::Out; [Console]::SetOut([IO.TextWriter]::Null); try { & $do | Out-Null } finally { [Console]::SetOut($was) } }
function Size($f) { if (Test-Path $f) { "$((Get-Item $f).Length) bytes" } else { 'not written' } }
function Shard($name, $features, $set) { $o = New-Options "$Out\$name"; $o.GenerateHistoryFragment = $false; & $set $o; Quiet { Write-Run $features $o } }
$few = { param($p, $n) @(1..$n | ForEach-Object { New-Scenario "$p$_" "$p works $_" }) }
Case 'server' 'where the CI summary sends a diagram' {
  Add-Call 'a1' 'Caller' 'Orders' 'POST' 'http://orders/orders' '{"card":"4111"}' 0; Add-Call 'b1' 'Caller' 'Stock' 'GET' 'http://stock/1' '{"id":1}' 0
  Shard 'server\a' (New-Feature 'Orders' (& $few 'a' 1)) { param($o) $o.PlantUmlServerBaseUrl = 'https://one.corp.example'; $o.WriteCiSummary = $true }
  Shard 'server\b' (New-Feature 'Stock' (& $few 'b' 1)) { param($o) $o.PlantUmlServerBaseUrl = 'https://two.corp.example' }
  $host0 = { param($f) ([regex]::Matches((Get-Content $f -Raw), '!\[diagram\]\((https?://[^/)]+)') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique) -join ', ' }
  "   the run's: $(& $host0 'server\a\CiSummary.md')"; Merge @('server\a\TestRunReport.json', '-o', 'server\one\TestRunReport.html', '--ci-summary'); "   its merge's: $(& $host0 'server\one\CiSummary.md')"
  Merge @('server\a\TestRunReport.json', 'server\b\TestRunReport.json', '-o', 'server\both\TestRunReport.html', '--ci-summary'); "   a merge of two that name two: [$(& $host0 'server\both\CiSummary.md')]" }
Case 'defaulted' 'a result that is a default' {
  $s = & $few 'd' 2; $s[1].ResultDefaulted = $true; Shard 'defaulted\run' (New-Feature 'Orders' $s) { }
  "   the run's Specifications.yml: $(Size 'defaulted\run\Specifications.yml')"; Merge @('defaulted\run\TestRunReport.json', '-o', 'defaulted\m\TestRunReport.html'); "   the merge's: $(Size 'defaulted\m\Specifications.yml')" }
Case 'retried' 'a shard, its re-run and one more of three, the suite says 6' {
  foreach ($r in 1, 2) { $s = & $few 'x' 2; $s | ForEach-Object { $_.Duration = [TimeSpan]::FromMilliseconds(100 * $r) }; Shard "retried\in\x$r" (New-Feature 'X' $s) { param($o) $o.ExpectedTestCount = [Func[int]]{ 6 } } }
  Shard 'retried\in\y' (New-Feature 'Y' (& $few 'y' 2)) { param($o) $o.ExpectedTestCount = [Func[int]]{ 6 } }
  Merge @('retried\in', '-o', 'retried\m\TestRunReport.html'); "   Specifications.yml: $(Size 'retried\m\Specifications.yml')"
  Shard 'retried\in\z' (New-Feature 'Z' (& $few 'z' 2)) { param($o) $o.ExpectedTestCount = [Func[int]]{ 6 } }
  Merge @('retried\in', '-o', 'retried\all\TestRunReport.html'); "   with the third shard: X works 1 is described $(([regex]::Matches((Get-Content 'retried\all\Specifications.yml' -Raw), 'x works 1')).Count) times" }
Case 'suites' 'two suites, 1 of 3 tests and 5 of 5' {
  Shard 'suites\in\p' (New-Feature 'P' (& $few 'p' 1)) { param($o) $o.SuiteName = 'P.Tests'; $o.ExpectedTestCount = [Func[int]]{ 3 } }
  Shard 'suites\in\q' (New-Feature 'Q' (& $few 'q' 5)) { param($o) $o.SuiteName = 'Q.Tests'; $o.ExpectedTestCount = [Func[int]]{ 5 } }
  Merge @('suites\in', '-o', 'suites\m\TestRunReport.html'); "   Specifications.yml: $(Size 'suites\m\Specifications.yml')" }
Case 'lean' 'shards told to write their data file alone' {
  Add-Call 'l1' 'Caller' 'Orders' 'GET' 'http://orders/1' '{"id":1}' 0
  Shard 'lean\run' (New-Feature 'Orders' (& $few 'l' 1)) { param($o) foreach ($n in 'GenerateTestRunReport', 'GenerateSpecificationsReport', 'GenerateSpecificationsData', 'GenerateComponentDiagram', 'GenerateLabsReport', 'GenerateFailuresDigest', 'WriteAgentInstructions', 'WriteQueryScript', 'GenerateServiceCard') { $o.$n = $false } }
  "   the shard: $((Get-ChildItem 'lean\run').Name -join ' ')"; Merge @('lean\run\TestRunReport.json', '-o', 'lean\m\TestRunReport.html'); "   the merge: $((Get-ChildItem 'lean\m').Name -join ' ')" }
Case 'names' '-o takes the name of a file the merge writes' {
  Shard 'names\run' (New-Feature 'Orders' (& $few 'n' 1)) { }; Merge @('names\run\TestRunReport.json', '-o', 'names\m\Specifications.html'); "   Specifications.html: $(Size 'names\m\Specifications.html')" }
Case 'title' 'one agreed colour, two diagram titles' {
  foreach ($k in 'a', 'b') { Shard "title\in\$k" (New-Feature "F$k" (& $few $k 1)) { param($o) $c = [Kronikol.ComponentDiagram.ComponentDiagramOptions]::new(); $c.Title = "Diagram $k"; $c.EmbedInTestRunReport = $false; $o.ComponentDiagramOptions = $c } }
  Merge @('title\in', '-o', 'title\m\TestRunReport.html'); "   title: $([regex]::Match([Kronikol.Reports.HtmlReportFile]::ReadPlain("$Out\title\m\TestRunReport.html"), '<title>(.*?)</title>').Groups[1].Value)" }
Case 'twice' 'one options object, a part of the suite and then all of it' {
  $o = New-Options "$Out\twice\part"; $o.ExpectedTestCount = [Func[int]]{ 3 }; Quiet { Write-Run (New-Feature 'T' (& $few 't' 1)) $o }; $o.ReportsFolderPath = "$Out\twice\whole"; Quiet { Write-Run (New-Feature 'T' (& $few 't' 3)) $o }
  "   the whole run's Specifications.yml: $(Size 'twice\whole\Specifications.yml')" }
Case 'old' 'one report that cannot say, beside two that agree' {
  foreach ($k in 'a', 'b', 'c') { Shard "old\in\$k" (New-Feature "F$k" (& $few $k 1)) { param($o) $o.TestRunReportTitle = 'Shop' } }
  $f = "$Out\old\in\c\TestRunReport.json"; $j = [System.Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText($f)); [void]$j.AsObject().Remove('reportOptions'); [IO.File]::WriteAllText($f, $j.ToJsonString())
  Merge @('old\in', '-o', 'old\m\TestRunReport.html'); "   title: $([regex]::Match([Kronikol.Reports.HtmlReportFile]::ReadPlain("$Out\old\m\TestRunReport.html"), '<title>(.*?)</title>').Groups[1].Value)"
  Merge @('old\m\TestRunReport.json', '-o', 'old\again\TestRunReport.html', '-t', 'Nightly'); Merge @('old\again\TestRunReport.json', '-o', 'old\third\TestRunReport.html'); "   named -t Nightly, then merged once more: $([regex]::Match([Kronikol.Reports.HtmlReportFile]::ReadPlain("$Out\old\third\TestRunReport.html"), '<title>(.*?)</title>').Groups[1].Value)" }
Case 'xml' 'an output that fails in a way of its own' {
  $s = & $few 'e' 1; $s[0].Steps[0].Text = "red $([char]27)[31m text"; Shard 'xml\run' (New-Feature 'Orders' $s) { param($o) $o.SpecificationsDataFormat = [Kronikol.Reports.DataFormat]::Xml }
  Merge @('xml\run\TestRunReport.json', '-o', 'xml\m\TestRunReport.html'); "   the merge: $((Get-ChildItem 'xml\m').Name -join ' ')" }
