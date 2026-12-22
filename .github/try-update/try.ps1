# Temporary: takes the published 1.9.0 to the published 2.0.0 on a fresh machine, one way per run.
param([string] $Arch, [string] $Way, [string] $Drive)
$ErrorActionPreference = 'Stop'

$machineFolder = "$env:ProgramFiles\FluentTaskScheduler"
$userFolder = "$env:LOCALAPPDATA\FluentTaskScheduler"
$newData = "$env:LOCALAPPDATA\TRGamer-tech\FluentTaskScheduler"
$folder = if ($Way -like '*just-me*') { $userFolder } else { $machineFolder }

function Get-Setup([string] $version, [string] $hash) {
  $file = "$env:RUNNER_TEMP\Setup-$version.msi"
  Invoke-WebRequest "https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V$version/Setup-$Arch.msi" -OutFile $file -MaximumRetryCount 3 -RetryIntervalSec 5
  $found = (Get-FileHash $file -Algorithm SHA256).Hash
  if ($hash -and $found -ne $hash) { throw "Setup-$Arch.msi of $version has the SHA-256 $found." }
  $file
}

function Install-Silently([string] $msi, [string[]] $properties, [string] $log) {
  $run = Start-Process msiexec.exe -ArgumentList (@('/i', "`"$msi`"", '/qn', '/norestart', '/l*v', "`"$env:TRY_PICTURES\$log.log`"") + $properties) -Wait -PassThru
  "installed $(Split-Path $msi -Leaf) $properties -> exit code $($run.ExitCode)"
}

function Show-State([string] $when) {
  ''
  "=== $when"
  foreach ($root in $machineFolder, $userFolder, $newData) {
    if (-not (Test-Path $root)) { "  ${root}: not there"; continue }
    "  ${root}: $((Get-ChildItem $root -Force | ForEach-Object { if ($_.PSIsContainer) { "$($_.Name)\" } else { $_.Name } }) -join ', ')"
    if (Test-Path "$root\current\FluentTaskScheduler.exe") { "      app: $((Get-Item "$root\current\FluentTaskScheduler.exe").VersionInfo.ProductVersion)" }
    if (Test-Path "$root\settings.json") { "      settings: reminder time $((Get-Content "$root\settings.json" -Raw | ConvertFrom-Json).ReminderLeadMinutes)" }
    if (Test-Path "$root\Scripts") { "      scripts: $((Get-ChildItem "$root\Scripts").Name -join ', ')" }
  }
  foreach ($hive in 'HKLM:', 'HKCU:') {
    Get-ItemProperty "$hive\Software\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue |
      Where-Object { $_.DisplayName -like '*FluentTaskScheduler*' } |
      ForEach-Object { "  listed in $hive $($_.PSChildName): version $($_.DisplayVersion)$(if ($_.SystemComponent) { ', hidden' }), $($_.UninstallString)" }
  }
  Get-Process FluentTaskScheduler, Update -ErrorAction SilentlyContinue | ForEach-Object { "  running: $($_.Id) $($_.Path)" }
}

function Stop-App {
  Get-Process FluentTaskScheduler -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep 2
}

# Waits until the updater has put the new version in place, and the app that starts then.
function Wait-ForUpdate {
  if ($LASTEXITCODE -ne 0) { 'nothing was pressed, so there is no update to wait for'; return }
  $limit = (Get-Date).AddSeconds(150)
  while ((Get-Date) -lt $limit) {
    $version = (Get-Item "$folder\current\FluentTaskScheduler.exe" -ErrorAction SilentlyContinue).VersionInfo.ProductVersion
    if ($version -like '2.0.0*' -and (Get-Process FluentTaskScheduler -ErrorAction SilentlyContinue) -and -not (Get-Process Update -ErrorAction SilentlyContinue)) { break }
    Start-Sleep 1
  }
  "the app in $folder is now $version"
  Start-Sleep 8
}

function Show-Logs {
  ''
  '=== logs'
  Get-Item "$folder\velopack.log", "$env:LOCALAPPDATA\velopack\*.log", "$env:TEMP\velopack*.log", "$userFolder\*Log*.txt", "$newData\*Log*.txt", "$newData\Logs\*" -ErrorAction SilentlyContinue |
    ForEach-Object { "--- $($_.FullName)"; Get-Content $_.FullName -Tail 60 }
}

$knownOld = @{ x64 = 'AFAD2A1E61E4B3F87C1EE2B7ED4E55CFAC9B13DBC5AF7CA99745DA4977539362' }[$Arch]
$knownNew = @{ x64 = '289CEF18D62CC7560E8B8FCCE343147513C61F8EA13F9A8789DB89606D0B839D'; arm64 = '20A45D3E0981BB27D3582CEE6260746F479BD4872F54DCB7B412366460DDD142' }[$Arch]
$old = Get-Setup '1.9.0' $knownOld
$new = Get-Setup '2.0.0' $knownNew

# --- 1.9.0, installed the way its dialog does it, or through the dialog itself
$forAll = 'ALLUSERS=1', 'MSIINSTALLPERUSER=""'
if ($Way -eq 'setup-dialogs') {
  & $Drive setup $old 'dialogs-of-1.9.0'
  Start-Sleep 5
  Stop-App
} elseif ($folder -eq $userFolder) {
  Install-Silently $old "INSTALLFOLDER=`"$folder`"" 'install-1.9.0'
} else {
  Install-Silently $old ($forAll + "INSTALLFOLDER=`"$folder`"") 'install-1.9.0'
}

# --- what a user of 1.9.0 has
New-Item -ItemType Directory -Force "$userFolder\Scripts" | Out-Null
$seen = if ($Way -like '*whats-new*') { 'V1.9.0' } else { 'V2.0.0' }
Set-Content "$userFolder\settings.json" "{ `"Theme`": `"Dark`", `"ReminderLeadMinutes`": 17, `"HasCompletedOnboarding`": true, `"LastSeenVersion`": `"$seen`" }"
Set-Content "$userFolder\Scripts\Saved with 1.9.0.ps1" "Write-Output 'Saved with 1.9.0'"
Show-State 'with 1.9.0'

$app = "$folder\FluentTaskScheduler.exe"   # what the shortcuts start
''
"=== $Way"
switch -Wildcard ($Way) {
  'check-without-admin-rights' {
    & $Drive start standard $app
    Start-Sleep 12
    & $Drive check 'check-without-admin-rights'
    Stop-App
  }
  'prompt-*' {
    & $Drive start $(if ($Way -like '*just-me*') { 'standard' } else { 'admin' }) $app
    & $Drive wait 150 'prompt'
    & $Drive press PrimaryButton
    Wait-ForUpdate
    & $Drive look 'after-the-update'
  }
  'check-at-once-as-admin' {
    & $Drive start admin $app
    & $Drive check 'check-at-once'
    Start-Sleep 20
    & $Drive look 'twenty-seconds-later'
    & $Drive press PrimaryButton
    Wait-ForUpdate
    & $Drive look 'after-the-update'
  }
  'whats-new-as-admin' {
    & $Drive start admin $app
    & $Drive wait 60 'first-dialog'
    '... nobody touches it for 40 seconds'
    Start-Sleep 40
    & $Drive press CloseButton
    Start-Sleep 5
    & $Drive wait 30 'second-dialog'
    & $Drive check 'then-check'
    & $Drive press PrimaryButton
    Wait-ForUpdate
    & $Drive look 'after-the-update'
  }
  'setup-for-everyone' {
    & $Drive start standard $app
    Start-Sleep 12
    & $Drive look 'with-1.9.0'
    Stop-App
    Install-Silently $new $forAll 'install-2.0.0'
  }
  'setup-silent' {
    Install-Silently $new @() 'install-2.0.0'
  }
  'setup-dialogs' {
    & $Drive setup $new 'dialogs-of-2.0.0'
    Start-Sleep 8
    & $Drive look 'after-the-setup'
  }
}
Show-State 'afterwards'

# --- the updated app, without administrator rights: does it start, and where are the user's files then?
$updated = @($machineFolder, $userFolder) | Where-Object { (Get-Item "$_\current\FluentTaskScheduler.exe" -ErrorAction SilentlyContinue).VersionInfo.ProductVersion -like '2.0.0*' } | Select-Object -First 1
if ($updated) {
  Stop-App
  ''
  "=== 2.0.0 in $updated, started without administrator rights"
  icacls "$updated\current\FluentTaskScheduler.exe"
  & $Drive start standard "$updated\FluentTaskScheduler.exe"
  Start-Sleep 10
  & $Drive look '2.0.0-without-admin-rights'
  Show-State 'after the first start of 2.0.0'
  Stop-App
}
Show-Logs
exit 0
