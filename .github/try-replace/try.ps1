# Temporary: puts the new build of 2.0.0 over an installed one, one way per run.
param([string] $Way, [string] $Drive, [string] $New, [string] $Published)
$ErrorActionPreference = 'Stop'

$machineFolder = "$env:ProgramFiles\FluentTaskScheduler"
$userFolder = "$env:LOCALAPPDATA\FluentTaskScheduler"
$newData = "$env:LOCALAPPDATA\TRGamer-tech\FluentTaskScheduler"
$begun = Get-Date

function Get-Old {
  $file = "$env:RUNNER_TEMP\Setup-1.9.0.msi"
  if (-not (Test-Path $file)) {
    Invoke-WebRequest "https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V1.9.0/Setup-x64.msi" -OutFile $file -MaximumRetryCount 3 -RetryIntervalSec 5
  }
  $file
}
if ((Get-FileHash $Published -Algorithm SHA256).Hash -ne '289CEF18D62CC7560E8B8FCCE343147513C61F8EA13F9A8789DB89606D0B839D') { throw 'That is not the published 2.0.0.' }

function Install([string] $msi, [string] $for, [string] $log) {
  $properties = switch ($for) {
    'everyone'     { 'ALLUSERS=1', 'MSIINSTALLPERUSER=""' }
    'everyone-old' { 'ALLUSERS=1', 'MSIINSTALLPERUSER=""', "INSTALLFOLDER=`"$machineFolder`"" }
    'just-me-old'  { , "INSTALLFOLDER=`"$userFolder`"" }
    default        { }
  }
  $clock = [System.Diagnostics.Stopwatch]::StartNew()
  $run = Start-Process msiexec.exe -ArgumentList (@('/i', "`"$msi`"", '/qn', '/norestart', '/l*v', "`"$env:TRY_PICTURES\$log.log`"") + $properties) -Wait -PassThru
  "installed $(Split-Path $msi -Leaf) $properties -> exit code $($run.ExitCode) after $([int] $clock.Elapsed.TotalSeconds) s"
}

function Get-Installed {
  @($machineFolder, $userFolder) + @(Get-PSDrive -PSProvider FileSystem | ForEach-Object { "$($_.Root)FluentTaskScheduler" }) |
    Where-Object { Test-Path "$_\current\FluentTaskScheduler.exe" }
}

function Show-State([string] $when) {
  ''
  "=== $when"
  foreach ($root in @(@(Get-Installed) + $machineFolder, $userFolder, $newData, (Split-Path $newData)) | Select-Object -Unique) {
    if (-not (Test-Path $root)) { "  ${root}: not there"; continue }
    "  ${root}: $((Get-ChildItem $root -Force | ForEach-Object { if ($_.PSIsContainer) { "$($_.Name)\" } else { $_.Name } }) -join ', ')"
    if (Test-Path "$root\current\FluentTaskScheduler.exe") {
      "      app: $((Get-Item "$root\current\FluentTaskScheduler.exe").VersionInfo.ProductVersion), $(@(Get-ChildItem "$root\current" -Recurse -File).Count) files, missing: $(('Microsoft.WinUI.dll', 'Microsoft.InteractiveExperiences.Projection.dll' | Where-Object { -not (Test-Path "$root\current\$_") }) -join ', ')"
    }
    if (Test-Path "$root\settings.json") { "      settings: reminder time $((Get-Content "$root\settings.json" -Raw | ConvertFrom-Json).ReminderLeadMinutes)" }
    if (Test-Path "$root\Scripts") { "      scripts: $((Get-ChildItem "$root\Scripts").Name -join ', ')" }
  }
  "  starts with Windows: $((Get-ItemProperty $runKey -ErrorAction SilentlyContinue).FluentTaskScheduler)"
  foreach ($hive in 'HKLM:', 'HKCU:') {
    Get-ItemProperty "$hive\Software\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue |
      Where-Object { $_.DisplayName -like '*FluentTaskScheduler*' } |
      ForEach-Object { "  listed in $hive $($_.PSChildName): version $($_.DisplayVersion)$(if ($_.SystemComponent) { ', hidden' }), $($_.InstallLocation)" }
  }
  Get-Process FluentTaskScheduler, Update -ErrorAction SilentlyContinue | ForEach-Object { "  running: $($_.Id) $($_.Path)" }
}

$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Set-StartWithWindows([string] $folder) {
  if (-not (Test-Path $runKey)) { New-Item $runKey -Force | Out-Null }
  Set-ItemProperty $runKey FluentTaskScheduler "`"$folder\current\FluentTaskScheduler.exe`""
}
function Stop-App { Get-Process FluentTaskScheduler -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }

function Add-UserFiles {
  New-Item -ItemType Directory -Force "$userFolder\Scripts", "$userFolder\ExecutionHistory" | Out-Null
  Set-Content "$userFolder\settings.json" '{ "Theme": "Dark", "ReminderLeadMinutes": 17, "HasCompletedOnboarding": true, "LastSeenVersion": "V2.0.0" }'
  Set-Content "$userFolder\Scripts\Saved with 1.9.0.ps1" "Write-Output 'Saved with 1.9.0'"
  Set-Content "$userFolder\ExecutionHistory\kept.txt" 'x'
}

function Start-Old([string] $folder) {
  & $Drive start standard "$folder\FluentTaskScheduler.exe"
  Start-Sleep 12
  & $Drive look 'with-the-old-version'
}


# Which build it is: both call themselves 2.0.0.
$newFiles = Split-Path $New
Expand-Archive "$newFiles\Portable-x64.zip" "$env:RUNNER_TEMP\new-portable"
Expand-Archive "$(Split-Path $Published)\Portable-x64.zip" "$env:RUNNER_TEMP\published-portable"
function Show-Build([string] $when) {
  foreach ($folder in Get-Installed) {
    foreach ($build in 'new', 'published') {
      $root = "$env:RUNNER_TEMP\$build-portable\current"
      $files = @(Get-ChildItem $root -Recurse -File)
      $other = @($files | Where-Object {
        $file = "$folder\current" + $_.FullName.Substring($root.Length)
        -not (Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath $_.FullName).Hash
      })
      "  ${when}: $($files.Count - $other.Count) of the $($files.Count) files of the $build build are in $folder$(if ($other.Count -in 1..12) { ", not: $($other.Name -join ', ')" })"
    }
  }
}

function Get-MsiLines([string] $log, [string] $pattern) {
  Select-String -Path "$env:TRY_PICTURES\$log.log" -Pattern $pattern | Select-Object -First 24 -ExpandProperty Line | ForEach-Object { "      msi: $($_.Substring(0, [Math]::Min(230, $_.Length)))" }
}
$interesting = 'Disallowing installation|RESTART MANAGER: (Did|Success|Fail|Will)|Doing action: (EndRunningApp|KeepUserFiles|RemoveExistingProducts|PutUserFilesBack|PreselectJustForYou)|(EndRunningApp|KeepUserFiles|PutUserFilesBack).*(error|Return value)|Error 17|Product: .* -- |WIX_UPGRADE_DETECTED property|MainEngineThread is returning'


''
"=== $Way"
$log = 'install-new'
switch ($Way) {
  # 1.9.0 for all users, updated from inside as administrator to the published 2.0.0, running.
  'dialogs-over-an-updated-one-for-everyone' {
    Install (Get-Old) 'everyone-old' 'install-1.9.0'; Add-UserFiles
    & $Drive start admin "$machineFolder\FluentTaskScheduler.exe"
    & $Drive wait 150 'prompt'
    & $Drive press PrimaryButton
    Start-Sleep 40; Stop-App
    & $Drive start standard "$machineFolder\FluentTaskScheduler.exe"; Start-Sleep 12; & $Drive hide; Set-StartWithWindows $machineFolder; Show-State 'updated from inside'; Show-Build 'before'
    & $Drive setup $New $log
    Start-Sleep 8
    & $Drive look 'after-the-setup'
  }
  # The published 2.0.0 by its own Setup, running, with its window hidden in the notification area.
  'dialogs-over-a-running-one-for-everyone' {
    Add-UserFiles
    Install $Published 'everyone' 'install-published'
    & $Drive start standard "$machineFolder\FluentTaskScheduler.exe"; Start-Sleep 12; & $Drive hide; Set-StartWithWindows $machineFolder; Show-State 'with the published 2.0.0'; Show-Build 'before'
    & $Drive setup $New $log
    Start-Sleep 8
    & $Drive look 'after-the-setup'
  }
  'dialogs-over-a-running-one-for-me' {
    Add-UserFiles
    Install $Published '' 'install-published'
    & $Drive start standard "$userFolder\FluentTaskScheduler.exe"; Start-Sleep 12; & $Drive hide; Set-StartWithWindows $userFolder; Show-State 'with the published 2.0.0'; Show-Build 'before'
    & $Drive setup $New $log
    Start-Sleep 8
    & $Drive look 'after-the-setup'
  }
  # What the published Setup makes of 1.9.0: an app without two of its files, which does not start.
  'over-a-broken-one' {
    Install (Get-Old) 'everyone-old' 'install-1.9.0'; Add-UserFiles
    Install $Published 'everyone' 'install-published'
    Show-State 'broken by the published Setup'; Show-Build 'before'
    & $Drive start standard "$machineFolder\FluentTaskScheduler.exe"; Start-Sleep 10; & $Drive look 'broken'
    Install $New 'everyone' $log
  }
  # The new Setup twice, and then the published one over the new one: somebody takes the wrong download.
  'twice-and-back' {
    Add-UserFiles
    Install $New 'everyone' 'install-first'
    Show-State 'with the new 2.0.0'; Show-Build 'after the first'
    Install $New 'everyone' 'install-again'
    Show-State 'and once more'; Show-Build 'after the second'
    Install $Published 'everyone' $log
  }
}
Get-MsiLines $log $interesting
Show-State 'afterwards'; Show-Build 'afterwards'

# --- does it start without administrator rights, and where are the user's files then?
foreach ($folder in Get-Installed) {
  Stop-App
  ''
  "=== the app in $folder, started without administrator rights"
  & $Drive start standard "$folder\FluentTaskScheduler.exe"
  Start-Sleep 10
  & $Drive look "started-$((Split-Path $folder -Parent) -replace '\W', '')"
}
Show-State 'after that start'
Stop-App

''
'=== what Windows noted'
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2; StartTime = $begun } -ErrorAction SilentlyContinue |
  Where-Object { $_.Message -like '*FluentTaskScheduler*' } | Select-Object -First 4 |
  ForEach-Object { "--- $($_.TimeCreated) $($_.ProviderName) $($_.Id)"; ($_.Message -split "`n" | Select-Object -First 14) -join "`n" }
exit 0
