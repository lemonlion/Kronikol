# swap.ps1 -Dll <built Kronikol.dll> -Out <file> -Src <folder of Reports sources>   puts the scripts and styles of a folder into a built library, no compile
param([string]$Dll, [string]$Out, [string]$Src)
$cecil = Get-ChildItem "$HOME\.nuget\packages\mono.cecil\*\lib\netstandard2.0\Mono.Cecil.dll" | Sort-Object FullName | Select-Object -Last 1
Add-Type -Path $cecil.FullName
$bytes = [IO.File]::ReadAllBytes($Dll)
$m = [Mono.Cecil.ModuleDefinition]::ReadModule([IO.MemoryStream]::new($bytes))
$n = 0; $seen = 0
for ($i = 0; $i -lt $m.Resources.Count; $i++) {
  $r = $m.Resources[$i]
  if ($r -isnot [Mono.Cecil.EmbeddedResource]) { continue }
  foreach ($f in Get-ChildItem $Src -File | Where-Object { $_.Extension -in '.js', '.css' }) {
    if (-not $r.Name.EndsWith($f.Name)) { continue }
    if ($r.Name.Length -gt $f.Name.Length -and $r.Name[$r.Name.Length - $f.Name.Length - 1] -ne '.') { continue }
    $seen++
    $new = [IO.File]::ReadAllBytes($f.FullName); $old = $r.GetResourceData()
    if ([Convert]::ToBase64String($new) -eq [Convert]::ToBase64String($old)) { continue }
    $m.Resources[$i] = [Mono.Cecil.EmbeddedResource]::new($r.Name, $r.Attributes, $new); $n++; "swapped $($r.Name): $($old.Length) -> $($new.Length)"
  }
}
$m.Write($Out); "$seen of the folder's files are in the library, $n changed"
