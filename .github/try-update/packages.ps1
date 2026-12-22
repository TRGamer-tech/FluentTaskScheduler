# Temporary: upgrades an installed 1.9.0 with winget or Chocolatey, the way their users do.
param([string] $Tool, [string] $For)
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

$old = "$env:RUNNER_TEMP\Setup-1.9.0.msi"
Invoke-WebRequest https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V1.9.0/Setup-x64.msi -OutFile $old
$properties = switch ($For) {
  everyone { "ALLUSERS=1 MSIINSTALLPERUSER=`"`" INSTALLFOLDER=`"$env:ProgramFiles\FluentTaskScheduler`"" }
  me { "INSTALLFOLDER=`"$env:LOCALAPPDATA\FluentTaskScheduler`"" }
}
$install = Start-Process msiexec.exe -ArgumentList "/i `"$old`" /qn /norestart $properties" -Wait -PassThru
"1.9.0 installed for ${For}: exit code $($install.ExitCode)"
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\FluentTaskScheduler\Scripts" | Out-Null
Set-Content "$env:LOCALAPPDATA\FluentTaskScheduler\settings.json" '{ "ReminderLeadMinutes": 17, "HasCompletedOnboarding": true }'
Set-Content "$env:LOCALAPPDATA\FluentTaskScheduler\Scripts\Saved before.ps1" "Write-Output 'Saved before'"
Show-State 'before'

# The packages of the trial release, from a small web server in place of GitHub's.
./packaging/Update-Manifests.ps1 -Version 2.0.1 -Downloads Dist
$server = Start-Process python -ArgumentList '-m http.server 8123 --directory Dist' -PassThru
Start-Sleep 3
foreach ($file in Get-ChildItem packaging -Recurse -File -Include *.yaml, chocolateyInstall.ps1) {
  (Get-Content $file -Raw).Replace('https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V2.0.1/', 'http://localhost:8123/').
    Replace('https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V$version/', 'http://localhost:8123/') | Set-Content $file -NoNewline
}

if ($Tool -eq 'choco') {
  Push-Location packaging/chocolatey
  choco pack
  choco install fluenttaskscheduler --source . -y --no-progress
  "choco ended with exit code $LASTEXITCODE"
  Pop-Location
} else {
  Get-Command winget -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
  if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
    Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe
    Start-Sleep 5
    $env:PATH += ";$env:LOCALAPPDATA\Microsoft\WindowsApps"
  }
  winget --version
  winget settings --enable LocalManifestFiles
  '--- what the public index says about the installed 1.9.0'
  winget list FluentTaskScheduler --accept-source-agreements --disable-interactivity
  winget upgrade --id TRGamer-tech.FluentTaskScheduler --accept-source-agreements --disable-interactivity
  winget show --id TRGamer-tech.FluentTaskScheduler --accept-source-agreements --disable-interactivity
  winget show --id TRGamer-tech.FluentTaskScheduler --versions --accept-source-agreements --disable-interactivity
  '--- the new manifest'
  winget validate --manifest packaging\winget
  winget upgrade --manifest packaging\winget --accept-package-agreements --accept-source-agreements --disable-interactivity --verbose-logs
  "winget upgrade ended with exit code $LASTEXITCODE"
  Show-State 'after winget upgrade'
  winget install --manifest packaging\winget --accept-package-agreements --accept-source-agreements --disable-interactivity --verbose-logs
  "winget install ended with exit code $LASTEXITCODE"
  winget list FluentTaskScheduler --disable-interactivity
  '--- its log'
  Get-ChildItem "$env:LOCALAPPDATA\Packages\Microsoft.DesktopAppInstaller_8wekyb3d8bbwe\LocalState\DiagOutputDir\*.log" -ErrorAction SilentlyContinue |
    Get-Content | Select-String 'FluentTask|Scope|SystemComponent|msiexec|installer args|correlat' | Select-Object -Last 90 -ExpandProperty Line
}
Show-State 'afterwards'
"  settings: $(Get-Content "$env:LOCALAPPDATA\TRGamer-tech\FluentTaskScheduler\settings.json" -Raw -ErrorAction SilentlyContinue)"
"  old place: $((Get-ChildItem "$env:LOCALAPPDATA\FluentTaskScheduler" -ErrorAction SilentlyContinue).Name -join ', ')"
$server | Stop-Process -Force -ErrorAction SilentlyContinue
exit 0
