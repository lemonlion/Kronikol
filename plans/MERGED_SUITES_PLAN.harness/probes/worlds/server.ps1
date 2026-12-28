param([string]$tool, [string]$in, [string]$out)
$ErrorActionPreference = 'Stop'
$aspnet = 'C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App\10.0.16'
$handler = [ResolveEventHandler] {
    param($sender, $e)
    $name = ([Reflection.AssemblyName]::new($e.Name)).Name
    foreach ($d in @($tool, $aspnet)) { $p = Join-Path $d "$name.dll"; if (Test-Path $p) { return [Reflection.Assembly]::LoadFrom($p) } }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($handler)
$asm = [Reflection.Assembly]::LoadFrom((Join-Path $tool 'Kronikol.Tool.dll'))
$m = $asm.GetType('Kronikol.Tool.Commands').GetMethod('Dispatch', [Reflection.BindingFlags]'Static,Public,NonPublic')
$w = [IO.StreamWriter]::new($out, $false, [Text.UTF8Encoding]::new($false))
$n = 0
foreach ($line in [IO.File]::ReadLines($in)) {
    $c = $line | ConvertFrom-Json
    $set = @()
    foreach ($p in $c.env.PSObject.Properties) { [Environment]::SetEnvironmentVariable($p.Name, $p.Value); $set += $p.Name }
    if ($c.cwd) { [Environment]::CurrentDirectory = $c.cwd }
    $o = [IO.StringWriter]::new(); $e = [IO.StringWriter]::new()
    try { $code = $m.Invoke($null, @([string[]]$c.args, $o, $e)) }
    catch { $code = -99; $ex = $_.Exception; while ($ex.InnerException) { $ex = $ex.InnerException }; $e.WriteLine("CRASH " + $ex.GetType().FullName + ": " + $ex.Message + "`n" + $ex.StackTrace) }
    foreach ($s in $set) { [Environment]::SetEnvironmentVariable($s, $null) }
    $w.WriteLine((@{ exit = $code; out = $o.ToString(); err = $e.ToString() } | ConvertTo-Json -Compress))
    $n++
}
$w.Dispose()
"$n commands"
