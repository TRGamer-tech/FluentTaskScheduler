# Temporary: winget with the new manifest, over an installed 1.9.0 and on a clean machine.
param([string] $For)
$ErrorActionPreference = 'Continue'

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

function Invoke-Winget([string[]] $arguments) {
  ">>> winget $($arguments -join ' ')"
  winget @arguments --accept-package-agreements --accept-source-agreements --disable-interactivity --verbose-logs |
    Where-Object { $_.Trim() -and $_ -notmatch '^\s*[-\\|/]\s*$|KB /|MB /|\u2588|\u2592' }
  "<<< exit code $LASTEXITCODE"
}

if ($For -in 'everyone', 'me') {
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

./packaging/Update-Manifests.ps1 -Version 2.0.1 -Downloads Dist
$server = Start-Process python -ArgumentList '-m http.server 8123 --directory Dist' -PassThru
Start-Sleep 3
foreach ($file in Get-ChildItem packaging/winget -File) {
  (Get-Content $file -Raw).Replace('https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V2.0.1/', 'http://localhost:8123/') | Set-Content $file -NoNewline
}

winget --version
winget settings --enable LocalManifestFiles
winget validate --manifest packaging\winget
$scope = if ($For -eq 'nobody-machine') { '--scope', 'machine' } else { @() }
if ($For -in 'everyone', 'me') {
  Invoke-Winget (@('upgrade', '--manifest', 'packaging\winget'))
  Show-State 'after winget upgrade'
}
Invoke-Winget (@('install', '--manifest', 'packaging\winget') + $scope)
Show-State 'after winget install'
Invoke-Winget (@('upgrade', '--manifest', 'packaging\winget'))
winget list FluentTaskScheduler --disable-interactivity | Where-Object { $_ -match 'Fluent' }
'>>> winget uninstall'
winget uninstall --manifest packaging\winget --disable-interactivity | Where-Object { $_.Trim() -and $_ -notmatch '^\s*[-\\|/]\s*$' }
"<<< exit code $LASTEXITCODE"
Show-State 'after winget uninstall'
'--- its log'
Get-ChildItem "$env:LOCALAPPDATA\Packages\Microsoft.DesktopAppInstaller_8wekyb3d8bbwe\LocalState\DiagOutputDir\WinGet-20*.log" -ErrorAction SilentlyContinue |
  Sort-Object LastWriteTime | Get-Content | Select-String 'not applicable|Installer \[|Completed installer|MSI|msiexec|args|Scope|FAIL' | Select-Object -First 80 -ExpandProperty Line
$server | Stop-Process -Force -ErrorAction SilentlyContinue
exit 0
