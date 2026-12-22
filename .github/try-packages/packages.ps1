# Temporary: installs the published 2.0.0 with a package manager, from the files in packaging/ as they are.
param([string] $Tool)
$ErrorActionPreference = 'Continue'
$settings = "$env:LOCALAPPDATA\TRGamer-tech\FluentTaskScheduler"

function Show-State([string] $when) {
  "=== $when"
  foreach ($hive in 'HKLM', 'HKCU') {
    Get-ItemProperty "${hive}:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue |
      Where-Object { $_.DisplayName -eq 'FluentTaskScheduler' } |
      ForEach-Object { "  listed in ${hive}: $($_.PSChildName), version $($_.DisplayVersion), $($_.InstallLocation) $(if ($_.SystemComponent) { '(hidden)' })" }
  }
  foreach ($folder in "$env:ProgramFiles\FluentTaskScheduler", "$env:LOCALAPPDATA\FluentTaskScheduler", "$env:USERPROFILE\scoop\apps\fluenttaskscheduler\current") {
    $exe = Get-Item "$folder\current\FluentTaskScheduler.exe" -ErrorAction SilentlyContinue
    if ($exe) {
      $answer = & $exe.FullName --list
      "  ${folder}: $($exe.VersionInfo.ProductVersion), $(@(Get-ChildItem "$folder\current" -Recurse -File).Count) files, --list names $(@($answer | ConvertFrom-Json).Count) tasks, exit code $LASTEXITCODE"
    }
  }
}
function Step([string] $what, [scriptblock] $do) {
  ">>> $what"
  $global:LASTEXITCODE = 0
  & $do 2>&1 | ForEach-Object { "$_" } | Where-Object { $_.Trim() -and $_ -notmatch '^\s*[-\\|/]\s*$|KB /|MB /|\u2588|\u2592|Progress:' }
  "<<< exit code $LASTEXITCODE"
}

"$([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture), $((Get-CimInstance Win32_OperatingSystem).Caption)"
switch ($Tool) {
  'scoop' {
    Invoke-Expression "& {$(Invoke-RestMethod get.scoop.sh)} -RunAsAdmin" | Out-Null
    $env:PATH = "$env:USERPROFILE\scoop\shims;$env:PATH"
    $manifest = "$PWD\packaging\scoop\fluenttaskscheduler.json"
    $scoop = scoop prefix scoop
    # Somebody who has 1.9.0 from a bucket, and the bucket gets the new manifest.
    $bucket = "$env:USERPROFILE\scoop\buckets\trial"
    New-Item -ItemType Directory -Force "$bucket\bucket" | Out-Null
    git -C $bucket init -q; git -C $bucket config user.name trial; git -C $bucket config user.email trial@localhost
    scoop config last_update (Get-Date).ToString('o') | Out-Null   # it would pull the buckets first, and this one has nowhere to pull from
    Copy-Item old-scoop.json "$bucket\bucket\fluenttaskscheduler.json"; git -C $bucket add -A; git -C $bucket commit -q -m old
    Step 'scoop install trial/fluenttaskscheduler, 1.9.0' { scoop install trial/fluenttaskscheduler }
    Show-State 'with 1.9.0 of Scoop'
    Copy-Item $manifest "$bucket\bucket\fluenttaskscheduler.json" -Force; git -C $bucket add -A; git -C $bucket commit -q -m new
    Step 'scoop update fluenttaskscheduler' { scoop update fluenttaskscheduler }
    Show-State 'after the update'
    Step 'FluentTaskScheduler --list, as a command' { $n = @(FluentTaskScheduler --list | ConvertFrom-Json).Count; "$n tasks" }
    Step 'FluentTaskScheduler --nonsense, as a command' { FluentTaskScheduler --nonsense }
    Step 'scoop uninstall' { scoop uninstall fluenttaskscheduler }
    Step 'scoop install <the file>' { scoop install $manifest }
    Show-State 'after a fresh installation'
    Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Scoop Apps" -ErrorAction SilentlyContinue | ForEach-Object { "  shortcut: $($_.Name)" }
    # What the bucket checks in a pull request.
    Step 'checkhashes' { & "$scoop\bin\checkhashes.ps1" -App fluenttaskscheduler -Dir "$bucket\bucket" }
    Step 'checkver' { & "$scoop\bin\checkver.ps1" -App fluenttaskscheduler -Dir "$bucket\bucket" }
    Step 'checkurls' { & "$scoop\bin\checkurls.ps1" -App fluenttaskscheduler -Dir "$bucket\bucket" }
    Step 'formatjson' { & "$scoop\bin\formatjson.ps1" -App fluenttaskscheduler -Dir "$bucket\bucket" }
    "  formatjson changed: $((git -C $bucket diff --ignore-space-at-eol --stat) -join ' ')"
    $validator = "$scoop\supporting\validator\bin\validator.exe"
    Step 'schema' { & $validator "$scoop\schema.json" $manifest }
  }
  'winget' {
    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
      Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe
      Start-Sleep 5; $env:PATH += ";$env:LOCALAPPDATA\Microsoft\WindowsApps"
    }
    "winget $(winget --version)"
    Step 'allow local manifests' { winget settings --enable LocalManifestFiles }
    Step 'winget validate' { winget validate --manifest packaging\winget }
    Step 'winget install' { winget install --manifest packaging\winget --accept-package-agreements --accept-source-agreements --disable-interactivity }
    Show-State 'after winget install'
    Step 'winget list' { winget list FluentTaskScheduler --accept-source-agreements --disable-interactivity }
    Step 'winget uninstall' { winget uninstall --manifest packaging\winget --accept-source-agreements --disable-interactivity }
    Show-State 'after winget uninstall'
    Step 'winget install --scope machine' { winget install --manifest packaging\winget --scope machine --accept-package-agreements --accept-source-agreements --disable-interactivity }
    Show-State 'after winget install --scope machine'
    Step 'what the public list has' { winget show --id TRGamer-tech.FluentTaskScheduler --versions --accept-source-agreements --disable-interactivity }
    Step 'winget install wingetcreate' { winget install --id Microsoft.WingetCreate -e --source winget --accept-package-agreements --accept-source-agreements --disable-interactivity }
    $env:PATH = [Environment]::GetEnvironmentVariable('PATH', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('PATH', 'User') + ";$env:LOCALAPPDATA\Microsoft\WindowsApps;$env:LOCALAPPDATA\Microsoft\WinGet\Links"
    Step 'wingetcreate submit --help' { wingetcreate submit --help }
  }
  'choco' {
    "Chocolatey $(choco --version)"
    Push-Location packaging\chocolatey
    Step 'choco pack' { choco pack }
    Get-ChildItem *.nupkg | ForEach-Object { "  $($_.Name)" }
    Step 'choco install' { choco install fluenttaskscheduler --source . -y --no-progress }
    Show-State 'after choco install'
    Step 'choco uninstall' { choco uninstall fluenttaskscheduler -y }
    Show-State 'after choco uninstall'
    Step 'what the public list has' { choco search fluenttaskscheduler --exact --all-versions }
    Step 'choco push --help' { choco push --help }
    Step 'choco apikey --help' { choco apikey --help }
    Pop-Location
  }
}
"  settings folder: $((Get-ChildItem $settings -ErrorAction SilentlyContinue).Name -join ', ')"
exit 0
