# Temporary: Scoop from 1.9.0 to the published 2.0.0, and the app called as a command.
$ErrorActionPreference = 'Continue'
"$([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture), $((Get-CimInstance Win32_OperatingSystem).Caption), PowerShell $($PSVersionTable.PSVersion)"
Invoke-Expression "& {$(Invoke-RestMethod get.scoop.sh)} -RunAsAdmin" | Out-Null
$env:PATH = "$env:USERPROFILE\scoop\shims;$env:PATH"
scoop config last_update (Get-Date).ToString('o') | Out-Null
$bucket = "$env:USERPROFILE\scoop\buckets\trial"
$inBucket = "$bucket\bucket\fluenttaskscheduler.json"
New-Item -ItemType Directory -Force "$bucket\bucket" | Out-Null
git -C $bucket init -q; git -C $bucket config user.name trial; git -C $bucket config user.email trial@localhost
function Set-Manifest([string] $file, [string] $what) { Copy-Item $file $inBucket -Force; git -C $bucket add -A; git -C $bucket commit -q --allow-empty -m $what }
function Show([string] $when) {
  $exe = Get-Item "$env:USERPROFILE\scoop\apps\fluenttaskscheduler\current\current\FluentTaskScheduler.exe" -ErrorAction SilentlyContinue
  "=== ${when}: $(if ($exe) { "$($exe.VersionInfo.ProductVersion), $(@(Get-ChildItem $exe.DirectoryName -Recurse -File).Count) files" } else { 'not installed' })"
}
$calls = @'
param([string] $Call)
"--- PowerShell $($PSVersionTable.PSVersion), $Call"
$global:LASTEXITCODE = 99
$a = & $Call --list
"  variable alone:        $(@($a).Count) lines, exit code $LASTEXITCODE"
Start-Sleep 4
$global:LASTEXITCODE = 99
$b = & $Call --list | ConvertFrom-Json
"  pipe:                  $(@($b).Count) tasks, exit code $LASTEXITCODE"
$global:LASTEXITCODE = 99
$c = & $Call --list | Out-String
"  pipe to Out-String:    $($c.Length) characters, exit code $LASTEXITCODE"
$global:LASTEXITCODE = 99
$d = & $Call --nonsense | Out-String
"  not understood, piped: starts with '$($d.Trim().Split("`n")[0].Trim())', exit code $LASTEXITCODE (2 is right)"
'@
Set-Content "$env:RUNNER_TEMP\calls.ps1" $calls

Set-Manifest .github\try-packages\old-scoop.json old
scoop install trial/fluenttaskscheduler
Show 'Scoop with 1.9.0'
Set-Manifest packaging\scoop\fluenttaskscheduler.json new
'>>> scoop update fluenttaskscheduler'
scoop update fluenttaskscheduler
Show 'after scoop update'

$exe = "$env:USERPROFILE\scoop\apps\fluenttaskscheduler\current\current\FluentTaskScheduler.exe"
'=== the exe itself, as the README says'
pwsh -NoProfile -File "$env:RUNNER_TEMP\calls.ps1" $exe
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:RUNNER_TEMP\calls.ps1" $exe
'=== the command of Scoop, bin = current\FluentTaskScheduler.exe'
Get-Content "$env:USERPROFILE\scoop\shims\fluenttaskscheduler.shim"
pwsh -NoProfile -File "$env:RUNNER_TEMP\calls.ps1" FluentTaskScheduler
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:RUNNER_TEMP\calls.ps1" FluentTaskScheduler
cmd /c "FluentTaskScheduler --list > %TEMP%\list.json"; "  cmd, into a file:      $((Get-Item "$env:TEMP\list.json").Length) bytes at once"
Start-Sleep 5; "  the same after 5 s:    $((Get-Item "$env:TEMP\list.json").Length) bytes"

'=== and with the bin line as it was, FluentTaskScheduler.exe'
Get-Process FluentTaskScheduler -ErrorAction SilentlyContinue | Stop-Process -Force
scoop uninstall fluenttaskscheduler
(Get-Content packaging\scoop\fluenttaskscheduler.json -Raw).Replace('"bin": "current\\FluentTaskScheduler.exe"', '"bin": "FluentTaskScheduler.exe"') | Set-Content "$env:RUNNER_TEMP\fluenttaskscheduler.json" -NoNewline
Set-Manifest "$env:RUNNER_TEMP\fluenttaskscheduler.json" oldbin
scoop install trial/fluenttaskscheduler
Get-Content "$env:USERPROFILE\scoop\shims\fluenttaskscheduler.shim"
pwsh -NoProfile -File "$env:RUNNER_TEMP\calls.ps1" FluentTaskScheduler
Get-Process FluentTaskScheduler -ErrorAction SilentlyContinue | ForEach-Object { "  still running: $($_.Path)" }
exit 0
