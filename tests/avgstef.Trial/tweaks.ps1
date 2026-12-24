# Applies every tweak for real: first each one alone (on, on again, undone), then all together, undone by avgstef itself.
. "$PSScriptRoot/shared.ps1"
$windows = Get-ItemProperty 'HKLM:/SOFTWARE/Microsoft/Windows NT/CurrentVersion'
"Windows: $($windows.ProductName) $($windows.DisplayVersion), build $($windows.CurrentBuild).$($windows.UBR), $env:PROCESSOR_ARCHITECTURE"

Tool trial probe
Tool trial snapshot before.txt
Tool trial each
Check ($script:Code -eq 0) "every tweak alone, code $script:Code"
Tool trial snapshot after-each.txt
Tool trial compare before.txt after-each.txt
Check ($script:Code -eq 0) 'Windows is as before after one by one'

Tool trial apply-all
Tool trial snapshot all-on.txt
$answer = try { (Invoke-WebRequest https://github.com -UseBasicParsing -TimeoutSec 30).StatusCode } catch { "$_" }
Check ($answer -eq 200) "the internet still works with everything on ($answer)"
Check ([bool](Get-Process explorer -ErrorAction SilentlyContinue)) 'the desktop still runs with everything on'

$exe = (Resolve-Path out/app/avgstef.exe).Path
$app = Start-Process $exe -PassThru
Start-Sleep 25
Check (-not $app.HasExited) 'avgstef runs with everything on'
Picture "tweaks all on $env:RUNNER_ARCH $($windows.CurrentBuild)"
if (-not $app.HasExited) { $app.CloseMainWindow() | Out-Null; if (-not $app.WaitForExit(20000)) { $app.Kill() } }

$undo = Start-Process $exe -ArgumentList '--undo-everything' -PassThru -Wait
Check ($undo.ExitCode -eq 0) "undo everything, code $($undo.ExitCode)"
if ($undo.ExitCode -ne 0) { Tool trial left }
Tool trial snapshot after-all.txt
Tool trial compare before.txt after-all.txt
Check ($script:Code -eq 0) 'Windows is as before after undo everything'
LogErrors
Finish
