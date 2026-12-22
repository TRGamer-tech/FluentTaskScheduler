# Temporary: winget with the final manifests, one part per job, every step with a time limit.
param([string] $Part)
$ErrorActionPreference = 'Continue'
function Invoke-Step([string] $line, [int] $seconds = 70) {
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
# The files of a local manifest carry the mark of the web, and SmartScreen asks about an unsigned Setup.
# Nobody can answer that here.
reg add HKLM\SOFTWARE\Policies\Microsoft\Windows\System /v EnableSmartScreen /t REG_DWORD /d 0 /f
reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer /v SmartScreenEnabled /t REG_SZ /d Off /f
reg add HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Attachments /v SaveZoneInformation /t REG_DWORD /d 1 /f
if (-not (Get-Command winget -ErrorAction SilentlyContinue) -or -not (winget --version)) {
  'winget does not answer, registering it for this account'
  Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe; Start-Sleep 5
}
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
    $get = @'
$dir = "$env:TEMP\fts-winget"
New-Item -ItemType Directory -Force $dir | Out-Null
'', '.installer', '.locale.en-US' | ForEach-Object { curl.exe -sSL -o "$dir\TRGamer-tech.FluentTaskScheduler$_.yaml" "https://raw.githubusercontent.com/TRGamer-tech/FluentTaskScheduler/main/packaging/winget/TRGamer-tech.FluentTaskScheduler$_.yaml" }
Get-ChildItem $dir | ForEach-Object { "$($_.Name) $($_.Length) bytes, SHA-256 of the file $((Get-FileHash $_.FullName).Hash.Substring(0, 16))" }
winget validate $dir
'@
    Invoke-Step $get
    "    x64 hash in it: $((Select-String -Path "$env:TEMP\fts-winget\*.installer.yaml" -Pattern 'InstallerSha256: (\w+)').Matches[0].Groups[1].Value)"
    Invoke-Step 'winget install -e --id Microsoft.WingetCreate --accept-package-agreements --accept-source-agreements' 150
    # With a token that is none, it gets as far as GitHub and no further.
    Invoke-Step 'wingetcreate submit --no-open --prtitle "New version: TRGamer-tech.FluentTaskScheduler version 2.0.0" --token none "$env:TEMP\fts-winget"' 60
    $choco = @'
$dir = "$env:TEMP\fts-choco"
New-Item -ItemType Directory -Force "$dir\tools" | Out-Null
cd $dir
'fluenttaskscheduler.nuspec', 'tools/chocolateyInstall.ps1' | ForEach-Object { curl.exe -sSL -o $_ "https://raw.githubusercontent.com/TRGamer-tech/FluentTaskScheduler/main/packaging/chocolatey/$_" }
choco pack
'@
    Invoke-Step $choco
    Get-ChildItem "$env:TEMP\fts-choco" -Recurse -File | ForEach-Object { "    $($_.FullName.Substring($env:TEMP.Length)) $($_.Length) bytes" }
    Push-Location "$env:TEMP\fts-choco"; tar -tf fluenttaskscheduler.2.0.0.nupkg | ForEach-Object { "      in the package: $_" }; Pop-Location
    Select-String -Path "$env:TEMP\fts-choco\tools\chocolateyInstall.ps1" -Pattern "pkgHash = '(\w+)'" | ForEach-Object { "      hash in the script: $($_.Matches[0].Groups[1].Value)" }
  }
}
exit 0
