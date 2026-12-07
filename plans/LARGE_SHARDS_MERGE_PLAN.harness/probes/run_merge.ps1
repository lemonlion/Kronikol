# Runs one `kronikol merge` and measures it (#244): exit code, wall time, peak working set and peak private bytes
# (polled every 100 ms; a timeline every second), stderr's last lines, the sizes written. Appends one row to -Tsv.
# Usage: pwsh -File run_merge.ps1 -Tool <exe> -Label <name> -OutDir <dir> -Output <dir>\merged.krkl -Tsv <file> -Inputs a.krkl,b.krkl
param(
    [Parameter(Mandatory)] [string] $Tool,
    [Parameter(Mandatory)] [string] $Label,
    [Parameter(Mandatory)] [string] $OutDir,
    [Parameter(Mandatory)] [string] $Output,
    [Parameter(Mandatory)] [string] $Tsv,
    [Parameter(Mandatory)] [string[]] $Inputs,
    [int] $TimeoutMinutes = 120,
    # NAME=VALUE pairs separated by ';', set for the merge process only (e.g. DOTNET_GCHeapHardLimit=0x1C0000000)
    [string] $Env = ''
)

$ErrorActionPreference = 'Stop'
# pwsh -File hands an array argument over as one comma-joined string
$Inputs = @($Inputs | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
New-Item -ItemType Directory -Force $OutDir | Out-Null
$stdout = Join-Path $OutDir 'stdout.txt'
$stderr = Join-Path $OutDir 'stderr.txt'
$timeline = Join-Path $OutDir 'timeline.csv'
$events = Join-Path $OutDir 'events.txt'
Remove-Item $events -ErrorAction SilentlyContinue

function Get-JsonLength([string] $path) {
    # A .krkl names its decoded length in its marker (bytes 16..23); a .json is its own length.
    $fs = [IO.File]::OpenRead($path)
    try {
        $head = New-Object byte[] 24
        $n = $fs.Read($head, 0, 24)
        if ($n -eq 24 -and [BitConverter]::ToUInt32($head, 0) -eq 0x184D2A50) { return [BitConverter]::ToInt64($head, 16) }
        return $fs.Length
    } finally { $fs.Dispose() }
}

$jsonLengths = $Inputs | ForEach-Object { Get-JsonLength $_ }
# The paths hold no spaces (checked), so they go as they are: quoting them inside an -ArgumentList array garbles them.
if (($Inputs + $Output) | Where-Object { $_ -match '\s' }) { throw 'A path with a space; this harness passes paths unquoted.' }
$argList = @('merge') + $Inputs + @('-o', $Output)

foreach ($pair in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $pair -split '=', 2; [Environment]::SetEnvironmentVariable($k, $v) }
$sw = [Diagnostics.Stopwatch]::StartNew()
$p = Start-Process -FilePath $Tool -ArgumentList $argList -NoNewWindow -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
$null = $p.Handle  # keeps the handle, so the exit code survives the exit
"t_s,ws_mb,private_mb,peak_ws_mb" | Set-Content $timeline
$peakWs = 0L; $peakPriv = 0L; $lastTick = -1; $seenOut = 0
$timedOut = $false
while (-not $p.HasExited) {
    try {
        $p.Refresh()
        $pw = $p.PeakWorkingSet64; $pp = $p.PeakPagedMemorySize64
        if ($pw -gt $peakWs) { $peakWs = $pw }
        if ($pp -gt $peakPriv) { $peakPriv = $pp }
        $tick = [int][math]::Floor($sw.Elapsed.TotalSeconds)
        if ($tick -ne $lastTick) {
            $lastTick = $tick
            "{0:F1},{1},{2},{3}" -f $sw.Elapsed.TotalSeconds, [math]::Round($p.WorkingSet64 / 1MB), [math]::Round($p.PrivateMemorySize64 / 1MB), [math]::Round($peakWs / 1MB) | Add-Content $timeline
            # stdout lines as they appear, with the time they were first seen: the phases of the merge
            if (Test-Path $stdout) {
                $lines = @(Get-Content $stdout -ErrorAction SilentlyContinue)
                for ($i = $seenOut; $i -lt $lines.Count; $i++) { ("{0,7:F1}s  {1}" -f $sw.Elapsed.TotalSeconds, $lines[$i]) | Add-Content $events }
                $seenOut = $lines.Count
            }
        }
    } catch { }
    if ($sw.Elapsed.TotalMinutes -gt $TimeoutMinutes) { $timedOut = $true; Stop-Process -Id $p.Id -Force; break }
    Start-Sleep -Milliseconds 100
}
$p.WaitForExit()
$sw.Stop()
$exit = $p.ExitCode
if (Test-Path $stdout) {
    $lines = @(Get-Content $stdout -ErrorAction SilentlyContinue)
    for ($i = $seenOut; $i -lt $lines.Count; $i++) { ("{0,7:F1}s  {1}" -f $sw.Elapsed.TotalSeconds, $lines[$i]) | Add-Content $events }
}

$html = [IO.Path]::ChangeExtension($Output, '.html')
$krkl = [IO.Path]::ChangeExtension($Output, '.krkl')
$json = [IO.Path]::ChangeExtension($Output, '.json')
$htmlBytes = if (Test-Path $html) { (Get-Item $html).Length } else { '' }
$dataPath = if (Test-Path $krkl) { $krkl } elseif (Test-Path $json) { $json } else { $null }
$dataBytes = if ($dataPath) { (Get-Item $dataPath).Length } else { '' }
$dataJson = if ($dataPath) { Get-JsonLength $dataPath } else { '' }
$errTail = if (Test-Path $stderr) { ((Get-Content $stderr -Tail 3 -ErrorAction SilentlyContinue) -join ' | ') -replace "`t", ' ' } else { '' }

if (-not (Test-Path $Tsv)) {
    "label`ttool`tinputs`tjson_bytes_each`tjson_bytes_total`texit`twall_s`tpeak_ws_gib`tpeak_private_gib`thtml_bytes`tdata_file`tdata_file_bytes`tdata_json_bytes`ttimed_out`tstderr_tail" | Set-Content $Tsv
}
$row = @(
    $Label,
    (Split-Path (Split-Path $Tool -Parent) -Leaf),
    (($Inputs | ForEach-Object { Split-Path $_ -Leaf }) -join '+'),
    ($jsonLengths -join '+'),
    (($jsonLengths | Measure-Object -Sum).Sum),
    $exit,
    ('{0:F1}' -f $sw.Elapsed.TotalSeconds),
    ('{0:F2}' -f ($peakWs / 1GB)),
    ('{0:F2}' -f ($peakPriv / 1GB)),
    $htmlBytes,
    $(if ($dataPath) { Split-Path $dataPath -Leaf } else { '' }),
    $dataBytes,
    $dataJson,
    $timedOut,
    $errTail
) -join "`t"
$row | Add-Content $Tsv
$row
