# Temporary: replaces an installed version with another one on a fresh machine, one way per run.
param([string] $Arch, [string] $Way, [string] $Drive, [string] $Helper, [string] $Own, [string] $OwnNewer)
$ErrorActionPreference = 'Stop'

$machineFolder = "$env:ProgramFiles\FluentTaskScheduler"
$userFolder = "$env:LOCALAPPDATA\FluentTaskScheduler"
$newData = "$env:LOCALAPPDATA\TRGamer-tech\FluentTaskScheduler"
$begun = Get-Date

function Get-Setup([string] $version, [string] $hash) {
  $file = "$env:RUNNER_TEMP\Setup-$version.msi"
  if (-not (Test-Path $file)) {
    Invoke-WebRequest "https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V$version/Setup-$Arch.msi" -OutFile $file -MaximumRetryCount 3 -RetryIntervalSec 5
  }
  $found = (Get-FileHash $file -Algorithm SHA256).Hash
  if ($hash -and $found -ne $hash) { throw "Setup-$Arch.msi of $version has the SHA-256 $found." }
  $file
}
function Get-Old { Get-Setup '1.9.0' @{ x64 = 'AFAD2A1E61E4B3F87C1EE2B7ED4E55CFAC9B13DBC5AF7CA99745DA4977539362' }[$Arch] }
function Get-Published { Get-Setup '2.0.0' @{ x64 = '289CEF18D62CC7560E8B8FCCE343147513C61F8EA13F9A8789DB89606D0B839D'; arm64 = '20A45D3E0981BB27D3582CEE6260746F479BD4872F54DCB7B412366460DDD142' }[$Arch] }

# The published 2.0.0 as the 2.0.1 that the release workflow would make of it: another number and
# product code, completed by the script that is to be tried.
function Get-Completed {
  $msi = "$env:RUNNER_TEMP\Setup-2.0.1.msi"
  if (Test-Path $msi) { return $msi }
  Copy-Item (Get-Published) $msi
  function Call($object, $name, $kind, $arguments) { $object.GetType().InvokeMember($name, [System.Reflection.BindingFlags] $kind, $null, $object, $arguments) }
  $installer = New-Object -ComObject WindowsInstaller.Installer
  $database = Call $installer 'OpenDatabase' 'InvokeMethod' @($msi, 1)
  foreach ($sql in "UPDATE ``Property`` SET ``Value`` = '2.0.1.0' WHERE ``Property`` = 'ProductVersion'",
                   "UPDATE ``Property`` SET ``Value`` = '$([guid]::NewGuid().ToString('B').ToUpperInvariant())' WHERE ``Property`` = 'ProductCode'",
                   "UPDATE ``Registry`` SET ``Value`` = '2.0.1' WHERE ``Name`` = 'DisplayVersion'",
                   'DELETE FROM `Upgrade`',
                   "INSERT INTO ``Upgrade`` (``UpgradeCode``, ``VersionMax``, ``Language``, ``Attributes``, ``ActionProperty``) VALUES ('{33487A7D-7536-5BBC-B401-C44E47A39EC1}', '2.0.1.0', '1033', 1, 'WIX_UPGRADE_DETECTED')",
                   "INSERT INTO ``Upgrade`` (``UpgradeCode``, ``VersionMin``, ``Language``, ``Attributes``, ``ActionProperty``) VALUES ('{33487A7D-7536-5BBC-B401-C44E47A39EC1}', '2.0.1.0', '1033', 2, 'WIX_DOWNGRADE_DETECTED')") {
    $view = Call $database 'OpenView' 'InvokeMethod' @($sql)
    Call $view 'Execute' 'InvokeMethod' $null | Out-Null
    Call $view 'Close' 'InvokeMethod' $null | Out-Null
  }
  $summary = Call $database 'SummaryInformation' 'GetProperty' @(1)
  Call $summary 'Property' 'SetProperty' @(9, [guid]::NewGuid().ToString('B').ToUpperInvariant()) | Out-Null
  Call $summary 'Persist' 'InvokeMethod' $null | Out-Null
  Call $database 'Commit' 'InvokeMethod' $null | Out-Null
  $summary, $view, $database, $installer | ForEach-Object { [System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($_) | Out-Null }
  [GC]::Collect(); [GC]::WaitForPendingFinalizers()
  & "$PSScriptRoot\..\..\packaging\Complete-Setup.ps1" -Setup $msi -Helper $Helper | Write-Host
  $msi
}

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
  foreach ($hive in 'HKLM:', 'HKCU:') {
    Get-ItemProperty "$hive\Software\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue |
      Where-Object { $_.DisplayName -like '*FluentTaskScheduler*' } |
      ForEach-Object { "  listed in $hive $($_.PSChildName): version $($_.DisplayVersion)$(if ($_.SystemComponent) { ', hidden' }), $($_.InstallLocation)" }
  }
  Get-Process FluentTaskScheduler, Update -ErrorAction SilentlyContinue | ForEach-Object { "  running: $($_.Id) $($_.Path)" }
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

function Get-MsiLines([string] $log, [string] $pattern) {
  Select-String -Path "$env:TRY_PICTURES\$log.log" -Pattern $pattern | Select-Object -First 24 -ExpandProperty Line | ForEach-Object { "      msi: $($_.Substring(0, [Math]::Min(230, $_.Length)))" }
}
$interesting = 'Disallowing installation|RESTART MANAGER: (Did|Success|Fail|Will)|Doing action: (EndRunningApp|KeepUserFiles|RemoveExistingProducts|PutUserFilesBack|PreselectJustForYou)|(EndRunningApp|KeepUserFiles|PutUserFilesBack).*(error|Return value)|Error 17|Product: .* -- |WIX_UPGRADE_DETECTED property|MainEngineThread is returning'

# Another account of this machine, with a profile and settings of its own.
function New-Account([string] $name, [switch] $Administrator) {
  $password = 'T1!' + [guid]::NewGuid().ToString('N')
  $script:credential = [pscredential]::new($name, (ConvertTo-SecureString $password -AsPlainText -Force))
  New-LocalUser $name -Password $credential.Password | Out-Null
  Add-LocalGroupMember Users $name -ErrorAction SilentlyContinue
  if ($Administrator) { Add-LocalGroupMember Administrators $name }
  Start-Process cmd.exe -ArgumentList '/c exit' -Credential $credential -LoadUserProfile -WorkingDirectory C:\Windows -Wait
  $script:userFolder = "C:\Users\$name\AppData\Local\FluentTaskScheduler"
  $script:newData = "C:\Users\$name\AppData\Local\TRGamer-tech\FluentTaskScheduler"
  New-Item -ItemType Directory -Force $newData | Out-Null
  Set-Content "$newData\settings.json" '{ "Theme": "Dark", "ReminderLeadMinutes": 17, "HasCompletedOnboarding": true, "LastSeenVersion": "V2.0.0" }'
}
function Start-AsAccount { Start-Process "$machineFolder\FluentTaskScheduler.exe" -Credential $credential -LoadUserProfile -UseNewEnvironment -WorkingDirectory $machineFolder }
function Watch-Updater([int[]] $pauses, [string] $name) {
  foreach ($pause in $pauses) { Start-Sleep $pause; "--- $pause seconds later"; & $Drive rights Update FluentTaskScheduler; & $Drive look "$name-$pause" Update }
}
$policies = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'

''
"=== $Way ($Arch)"
$log = 'install-new'
switch ($Way) {
  # The app of this branch as 1.9.5, for all users. An administrator with User Account Control on:
  # this machine says yes to its question by itself.
  'update-for-everyone-by-an-administrator' {
    New-Account tester -Administrator
    Install $Own 'everyone' $log
    Start-AsAccount
    & $Drive wait 150 'prompt'
    & $Drive rights FluentTaskScheduler
    & $Drive press PrimaryButton
    Watch-Updater 2, 5 'after-restart-now'
    & $Drive answer Update 'the-updaters-question' 'OK'
    Watch-Updater 3, 10, 20 'after-the-answer'
    & $Drive look 'the-app-afterwards'
  }
  # Somebody who is no administrator. First they say no to the updater, then Windows says no.
  'update-for-everyone-refused' {
    New-Account visitor
    Set-ItemProperty $policies ConsentPromptBehaviorUser 0
    Install $Own 'everyone' $log
    Start-AsAccount
    foreach ($answer in 'Cancel', 'OK') {
      & $Drive wait 150 "prompt-$answer"
      & $Drive press PrimaryButton
      Watch-Updater 5 "question-$answer"
      & $Drive answer Update "answer-$answer" $answer
      Watch-Updater 3, 12 "after-$answer"
      & $Drive look "the-app-after-$answer"
    }
  }
  # A running 2.0.0, with its window hidden in the notification area.
  'completed-over-a-running-2.0.0' {
    Add-UserFiles
    Install (Get-Published) 'everyone' 'install-2.0.0'
    & $Drive start standard "$machineFolder\FluentTaskScheduler.exe"; Start-Sleep 12; & $Drive hide; Show-State 'with 2.0.0'
    Install (Get-Completed) 'everyone' $log
  }
  'completed-dialogs-over-a-running-2.0.0' {
    Add-UserFiles
    Install (Get-Published) 'everyone' 'install-2.0.0'
    & $Drive start standard "$machineFolder\FluentTaskScheduler.exe"; Start-Sleep 12; & $Drive hide; Show-State 'with 2.0.0'
    & $Drive setup (Get-Completed) $log
    Start-Sleep 8
    & $Drive look 'after-the-setup'
  }
  # 1.9.0 for all users, updated from inside as administrator, running, then the Setup.
  'completed-dialogs-over-an-updated-one-for-everyone' {
    Install (Get-Old) 'everyone-old' 'install-1.9.0'; Add-UserFiles
    & $Drive start admin "$machineFolder\FluentTaskScheduler.exe"
    & $Drive wait 150 'prompt'
    & $Drive press PrimaryButton
    Start-Sleep 40; Stop-App
    & $Drive start standard "$machineFolder\FluentTaskScheduler.exe"; Start-Sleep 12; & $Drive hide; Show-State 'updated from inside to 2.0.0'
    & $Drive setup (Get-Completed) $log
    Start-Sleep 8
    & $Drive look 'after-the-setup'
  }
  # What comes after: this branch as 2.0.1 and as 2.0.2, both the way a release makes them.
  'own-over-own' {
    Add-UserFiles
    Install $Own '' 'install-2.0.1'
    $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
    Set-ItemProperty $run FluentTaskScheduler "`"$userFolder\current\FluentTaskScheduler.exe`""
    & $Drive start standard "$userFolder\FluentTaskScheduler.exe"; Start-Sleep 12; & $Drive hide; Show-State 'with 2.0.1'
    Install $OwnNewer '' $log
    "starts with Windows: $((Get-ItemProperty $run).FluentTaskScheduler)"
    Show-State 'with 2.0.2'
    & $Drive start standard "$userFolder\FluentTaskScheduler.exe"; Start-Sleep 12; & $Drive look 'started-2.0.2'; & $Drive hide
    $gone = Start-Process msiexec.exe -ArgumentList '/x', "`"$OwnNewer`"", '/qn', '/norestart', '/l*v', "`"$env:TRY_PICTURES\uninstall.log`"" -Wait -PassThru
    "uninstalled while it was running -> exit code $($gone.ExitCode)"
  }
}
Get-MsiLines $log $interesting
Show-State 'afterwards'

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
if ($Way -like 'update-for-everyone*') {
  Get-Item "$machineFolder\velopack.log", "$(Split-Path $userFolder)\velopack\*.log", "$(Split-Path $userFolder)\Temp\velopack*.log", "$newData\*Log*.txt" -ErrorAction SilentlyContinue |
    ForEach-Object { "--- $($_.FullName)"; Get-Content $_.FullName -Tail 120 }
}
exit 0
