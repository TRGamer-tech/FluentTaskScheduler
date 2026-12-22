# Temporary: winget with the final manifests, one part per job, every step with a time limit.
param([string] $Part)
$ErrorActionPreference = 'Continue'
function Invoke-Step([string] $line, [int] $seconds = 100) {
  ">>> $line"
  $out = "$env:RUNNER_TEMP\step-$(Get-Random).txt"
  $code = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes("`$ProgressPreference='SilentlyContinue'; `$env:PATH += ';' + [Environment]::GetEnvironmentVariable('PATH','User') + ';' + `$env:LOCALAPPDATA + '\Microsoft\WindowsApps;' + `$env:LOCALAPPDATA + '\Microsoft\WinGet\Links'; $line; exit `$LASTEXITCODE"))
  $p = Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -EncodedCommand $code" -PassThru -NoNewWindow -RedirectStandardOutput $out -RedirectStandardError "$out.err"
  $null = $p.Handle
  $done = $p.WaitForExit($seconds * 1000)
  if (-not $done) {
    "!!! still running after $seconds s, and with it:"
    Get-CimInstance Win32_Process | Where-Object { $_.CreationDate -gt (Get-Date).AddSeconds(-$seconds - 5) } | ForEach-Object { "      $($_.ProcessId) from $($_.ParentProcessId): $($_.Name) $("$($_.CommandLine)".Substring(0, [Math]::Min(150, "$($_.CommandLine)".Length)))" } | Select-Object -First 14
    taskkill /T /F /PID $p.Id | Out-Null
  }
  Get-Content $out, "$out.err" -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_.Trim() -and $_ -notmatch '^\s*[-\\|/]\s*$|KB /|MB /|\u2588|\u2592|^#< CLIXML|<Objs ' } | ForEach-Object { "    $_" }
  "<<< $(if ($done) { "exit code $($p.ExitCode)" } else { 'ended by me' })"
}
function Show-State([string] $when) {
  "=== $when"
  foreach ($hive in 'HKLM', 'HKCU') {
    Get-ItemProperty "${hive}:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -eq 'FluentTaskScheduler' } |
      ForEach-Object { "    listed in ${hive}: $($_.PSChildName), version $($_.DisplayVersion), $($_.InstallLocation) $(if ($_.SystemComponent) { '(hidden)' })" }
  }
  foreach ($folder in "$env:ProgramFiles\FluentTaskScheduler", "$env:LOCALAPPDATA\FluentTaskScheduler") {
    $exe = Get-Item "$folder\current\FluentTaskScheduler.exe" -ErrorAction SilentlyContinue
    if ($exe) { "    ${folder}: $($exe.VersionInfo.ProductVersion), $(@(Get-ChildItem "$folder\current" -Recurse -File).Count) files, lists $(@(& $exe.FullName --list | ConvertFrom-Json).Count) tasks" }
  }
}
"$([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture), $((Get-CimInstance Win32_OperatingSystem).Caption), part $Part"
$agree = '--accept-package-agreements --accept-source-agreements --disable-interactivity'
Invoke-Step 'winget --version'
Invoke-Step 'winget settings --enable LocalManifestFiles'
switch ($Part) {
  'user' {
    Invoke-Step 'winget validate --manifest packaging\winget'
    Invoke-Step "winget install --manifest packaging\winget $agree"
    Show-State 'after winget install'
    Invoke-Step 'winget list FluentTaskScheduler --accept-source-agreements --disable-interactivity'
    Invoke-Step 'winget uninstall --manifest packaging\winget --silent --accept-source-agreements --disable-interactivity'
    Show-State 'after winget uninstall'
  }
  'machine' {
    Invoke-Step "winget install --manifest packaging\winget --scope machine $agree"
    Show-State 'after winget install --scope machine'
    Invoke-Step 'winget show --id TRGamer-tech.FluentTaskScheduler --versions --accept-source-agreements --disable-interactivity'
  }
  'guide' {
    # What the maintainer gets told to type, in Windows PowerShell.
    Invoke-Step 'cd $env:TEMP; curl.exe -sSL -o fts.zip https://github.com/TRGamer-tech/FluentTaskScheduler/archive/refs/heads/main.zip; Expand-Archive fts.zip . -Force; cd FluentTaskScheduler-main\packaging; Get-ChildItem | ForEach-Object Name; winget validate winget'
    Invoke-Step 'winget install -e --id Microsoft.WingetCreate --accept-package-agreements --accept-source-agreements' 150
    Invoke-Step '(Get-Command wingetcreate).Source; wingetcreate --version' 40
    Invoke-Step 'wingetcreate submit --help' 40
    Invoke-Step 'wingetcreate token --help' 40
  }
}
exit 0
