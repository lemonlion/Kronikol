# small helpers over a Kronikol.dll loaded into pwsh: no build. Dot-source it with $Dll set
$ErrorActionPreference = 'Stop'
$script:dll = $Dll
Add-Type -Path $script:dll
function New-Step([string]$kw, [string]$text) { $s = [Kronikol.Reports.ScenarioStep]::new(); $s.Keyword = $kw; $s.Text = $text; $s.Status = [Kronikol.Reports.ExecutionResult]::Passed; $s }
function New-Scenario([string]$id, [string]$name, [string]$result = 'Passed') {
  $s = [Kronikol.Reports.Scenario]::new(); $s.Id = $id; $s.DisplayName = $name; $s.Result = [Kronikol.Reports.ExecutionResult]$result
  $s.Duration = [TimeSpan]::FromMilliseconds(120); $s.IsHappyPath = $true
  $s.Steps = [Kronikol.Reports.ScenarioStep[]]@((New-Step 'Given' 'a customer'), (New-Step 'Then' $name)); $s }
function New-Feature([string]$name, $scenarios) { $f = [Kronikol.Reports.Feature]::new(); $f.DisplayName = $name; $f.Scenarios = [Kronikol.Reports.Scenario[]]@($scenarios); $f }
function New-Options([string]$folder) { $o = [Kronikol.ReportConfigurationOptions]::new(); $o.ReportsFolderPath = $folder; $o.GenerateMergeableData = $true; $o.CompressTestRunReport = $false; $o.WriteHistoryLedger = $false; $o.SuiteName = 'Review.Tests'; $o }
function Write-Run($features, $options) {
  $t = [DateTime]::SpecifyKind([DateTime]'2026-12-27T10:00:00', 'Utc')
  [Kronikol.Reports.ReportGenerator]::CreateStandardReportsWithDiagrams([Kronikol.Reports.Feature[]]@($features), $t, $t.AddSeconds(30), $options) }
$script:oneMethod = [Kronikol.Tracking.RequestResponseLog].GetProperty('Method').PropertyType
$script:oneStatus = [Kronikol.Tracking.RequestResponseLog].GetConstructors()[0].GetParameters()[12].ParameterType
if ($script:oneStatus.Name -like 'Nullable*') { $script:oneStatus = $script:oneStatus.GenericTypeArguments[0] }
function One($type, $value) { foreach ($m in $type.GetMethods() | Where-Object Name -eq 'op_Implicit') { if ($m.GetParameters()[0].ParameterType.IsInstanceOfType($value)) { return $m.Invoke($null, @($value)) } }; throw "no conversion of $value to $type" }
function Add-Call([string]$test, [string]$caller, [string]$service, [string]$method, [string]$uri, [string]$body, [int]$at, [string]$category = $null) {
  $t = [Guid]::NewGuid(); $p = [Guid]::NewGuid(); $h = [System.ValueTuple[string,string][]]@()
  $m = if ($category) { One $script:oneMethod $method } else { One $script:oneMethod ([System.Net.Http.HttpMethod]::new($method)) }
  $c = One $script:oneStatus ([System.Net.HttpStatusCode]::OK)
  $start = [DateTimeOffset]'2026-12-27T10:00:00Z'
  $ctor = [Kronikol.Tracking.RequestResponseLog].GetConstructors()[0]
  foreach ($type in 'Request','Response') {
    $args0 = @($test, $test, $m, $body, [Uri]$uri, $h, $service, $caller, [Kronikol.Tracking.RequestResponseType]$type, $t, $p, $false, $(if ($type -eq 'Response') { $c } else { $null }), [Kronikol.Tracking.RequestResponseMetaType]::Default, $(if ($category) { $category } else { $null }), $null)
    $log = $ctor.Invoke($args0); $log.Timestamp = $start.AddMilliseconds($at + $(if ($type -eq 'Response') { 20 } else { 0 }))
    [Kronikol.Tracking.RequestResponseLogger]::Log($log) } }
