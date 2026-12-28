# processor seconds and peak memory of one command: measure.ps1 <label> <exe> <args...>
param([string]$Label, [string]$Exe, [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest)
$i = New-Object System.Diagnostics.ProcessStartInfo $Exe
foreach ($a in $Rest) { [void]$i.ArgumentList.Add($a) }
$i.RedirectStandardOutput = $true; $i.RedirectStandardError = $true; $i.UseShellExecute = $false
$p = [System.Diagnostics.Process]::Start($i); $h = $p.Handle
$o = $p.StandardOutput.ReadToEndAsync(); $e = $p.StandardError.ReadToEndAsync()
$peak = 0; while (-not $p.WaitForExit(200)) { $p.Refresh(); if ($p.PeakWorkingSet64 -gt $peak) { $peak = $p.PeakWorkingSet64 } }
"{0}`texit {1}`t{2:F1} s of processor`t{3:F1} s by the clock`tpeak {4:F0} MB" -f $Label, $p.ExitCode, $p.TotalProcessorTime.TotalSeconds, ($p.ExitTime - $p.StartTime).TotalSeconds, ($peak / 1MB)
