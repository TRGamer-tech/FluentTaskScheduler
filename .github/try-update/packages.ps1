# Temporary: winget with a source that has the new manifest, over an installed 1.9.0.
param([string] $For, [string] $Do, [string] $Manifest = 'new')
$ErrorActionPreference = 'Continue'
$id = 'TRGamer-tech.FluentTaskScheduler'

function Show-State([string] $when) {
  "=== $when"
  foreach ($hive in 'HKLM', 'HKCU') {
    Get-ItemProperty "${hive}:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue |
      Where-Object { $_.DisplayName -eq 'FluentTaskScheduler' } |
      ForEach-Object { "  listed in ${hive}: $($_.PSChildName), version $($_.DisplayVersion), $($_.InstallLocation) $(if ($_.SystemComponent) { '(hidden)' })" }
  }
  foreach ($folder in "$env:ProgramFiles\FluentTaskScheduler", "$env:LOCALAPPDATA\FluentTaskScheduler", 'C:\FluentTaskScheduler', 'D:\FluentTaskScheduler') {
    $exe = Get-Item "$folder\current\FluentTaskScheduler.exe" -ErrorAction SilentlyContinue
    if ($exe) { "  ${folder}: version $($exe.VersionInfo.FileVersion)" }
  }
}

function Invoke-Winget {
  ">>> winget $($args -join ' ')"
  winget @args --disable-interactivity | Where-Object { $_.Trim() -and $_ -notmatch '^\s*[-\\|/]\s*$|KB /|MB /|\u2588|\u2592' }
  "<<< exit code $LASTEXITCODE"
}

if ($For -ne 'nobody') {
  $old = "$env:RUNNER_TEMP\Setup-1.9.0.msi"
  Invoke-WebRequest https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V1.9.0/Setup-x64.msi -OutFile $old
  $properties = switch ($For) {
    everyone { "ALLUSERS=1 MSIINSTALLPERUSER=`"`" INSTALLFOLDER=`"$env:ProgramFiles\FluentTaskScheduler`"" }
    me { "INSTALLFOLDER=`"$env:LOCALAPPDATA\FluentTaskScheduler`"" }
  }
  $install = Start-Process msiexec.exe -ArgumentList "/i `"$old`" /qn /norestart $properties" -Wait -PassThru
  "1.9.0 installed for ${For}: exit code $($install.ExitCode)"
}
Show-State 'before'

./packaging/Update-Manifests.ps1 -Version 2.0.1 -Downloads Dist | Out-Null
python -m pip install --quiet pyyaml
$openssl = (Get-Command openssl).Source
& $openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj /CN=localhost -addext 'subjectAltName=DNS:localhost' -keyout "$env:RUNNER_TEMP\key.pem" -out "$env:RUNNER_TEMP\cert.pem" 2>$null
Import-Certificate -FilePath "$env:RUNNER_TEMP\cert.pem" -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
$files = Start-Process python -ArgumentList '-m http.server 8123 --directory Dist' -PassThru -NoNewWindow -RedirectStandardError "$env:RUNNER_TEMP\files.log"
$source = Start-Process python -ArgumentList ".github/try-update/source.py packaging/winget $Manifest `"$env:RUNNER_TEMP\cert.pem`" `"$env:RUNNER_TEMP\key.pem`"" -PassThru -NoNewWindow -RedirectStandardOutput "$env:RUNNER_TEMP\source.log" -RedirectStandardError "$env:RUNNER_TEMP\source-errors.log"
Start-Sleep 4

winget --version
Invoke-Winget source add --name trial --arg https://localhost:8443/api --type Microsoft.Rest --accept-source-agreements
Invoke-Winget upgrade --source trial
Invoke-Winget $Do --id $id --exact --source trial --accept-package-agreements --accept-source-agreements --verbose-logs
Show-State "after winget $Do"
Invoke-Winget upgrade --id $id --exact --source trial
Invoke-Winget list --id $id --source trial
Invoke-Winget uninstall --id $id --exact --source trial
Show-State 'after winget uninstall'
'--- what the source was asked'
Get-Content "$env:RUNNER_TEMP\source.log" | Select-Object -First 25
Get-Content "$env:RUNNER_TEMP\source-errors.log" | Select-Object -First 25
'--- how winget chose'
Get-ChildItem "$env:LOCALAPPDATA\Packages\Microsoft.DesktopAppInstaller_8wekyb3d8bbwe\LocalState\DiagOutputDir\WinGet-20*.log" -ErrorAction SilentlyContinue |
  Sort-Object LastWriteTime | Get-Content | Select-String '\[CLI \] (Installer|Selected|Starting)|\[FAIL\]' | Select-Object -First 40 -ExpandProperty Line
$files, $source | Stop-Process -Force -ErrorAction SilentlyContinue
exit 0
