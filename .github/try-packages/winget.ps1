# Temporary: winget with its public list, over an installed 1.9.0 and on a clean computer.
param([string] $Part)
$ErrorActionPreference = 'Continue'
function Invoke-Step([string] $line, [int] $seconds = 110) {
  ">>> $line"
  $out = "$env:RUNNER_TEMP\step-$(Get-Random).txt"
  $code = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes("`$ProgressPreference='SilentlyContinue'; `$env:PATH += ';' + [Environment]::GetEnvironmentVariable('PATH','User') + ';' + `$env:LOCALAPPDATA + '\Microsoft\WindowsApps;' + `$env:LOCALAPPDATA + '\Microsoft\WinGet\Links'; $line; exit `$LASTEXITCODE"))
  $p = Start-Process powershell.exe -ArgumentList "-NoProfile -OutputFormat Text -ExecutionPolicy Bypass -EncodedCommand $code" -PassThru -NoNewWindow -RedirectStandardOutput $out -RedirectStandardError "$out.err"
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
if (-not (Get-Command winget -ErrorAction SilentlyContinue) -or -not (winget --version)) {
  'winget does not answer, registering it for this account'
  Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe; Start-Sleep 5
}
Invoke-Step 'winget --version'
$id = 'TRGamer-tech.FluentTaskScheduler'
if ($Part -ne 'nobody') {
  $old = "$env:RUNNER_TEMP\Setup-1.9.0.msi"
  Invoke-WebRequest https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V1.9.0/Setup-x64.msi -OutFile $old
  $properties = if ($Part -eq 'everyone') { "ALLUSERS=1 MSIINSTALLPERUSER=`"`" INSTALLFOLDER=`"$env:ProgramFiles\FluentTaskScheduler`"" } else { "INSTALLFOLDER=`"$env:LOCALAPPDATA\FluentTaskScheduler`"" }
  $install = Start-Process msiexec.exe -ArgumentList "/i `"$old`" /qn /norestart $properties" -Wait -PassThru
  "1.9.0 installed for ${Part}: exit code $($install.ExitCode)"
  New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\FluentTaskScheduler\Scripts" | Out-Null
  Set-Content "$env:LOCALAPPDATA\FluentTaskScheduler\settings.json" '{ "ReminderLeadMinutes": 17, "HasCompletedOnboarding": true, "LastSeenVersion": "V2.0.0" }'
  Set-Content "$env:LOCALAPPDATA\FluentTaskScheduler\Scripts\Saved before.ps1" "Write-Output 'Saved before'"
}
$quiet = '--accept-source-agreements --disable-interactivity'
Invoke-Step 'winget source update --name winget'
Invoke-Step "winget show --id $id --exact --source winget --versions $quiet"
Invoke-Step "winget list --id $id --exact --source winget $quiet"
$do = if ($Part -eq 'nobody') { 'install' } else { 'upgrade' }
Invoke-Step "winget $do --id $id --exact --source winget --accept-package-agreements $quiet"
Show-State "after winget $do"
Invoke-Step "winget list --id $id --exact --source winget $quiet"
Invoke-Step "winget upgrade --id $id --exact --source winget $quiet"
"  settings: $(Get-Content "$env:LOCALAPPDATA\TRGamer-tech\FluentTaskScheduler\settings.json" -Raw -ErrorAction SilentlyContinue)"
"  scripts: $((Get-ChildItem "$env:LOCALAPPDATA\TRGamer-tech\FluentTaskScheduler\Scripts" -ErrorAction SilentlyContinue).Name -join ', ')"
Invoke-Step "winget uninstall --id $id --exact --source winget --silent $quiet"
Show-State 'after winget uninstall'
exit 0
