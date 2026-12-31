$ErrorActionPreference = 'Stop'

$packageName   = 'fluenttaskscheduler'
$toolsDir      = "$(Split-Path -parent $MyInvocation.MyCommand.Definition)"
$version       = '2.0.2'

$isArm64 = ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') -or ($env:PROCESSOR_ARCHITEW6432 -eq 'ARM64')

$pkgUrl = "https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V$version/Setup-x64.msi"
$pkgHash = '404DCAE53C98D97892D37161B1F6267288DF90F85FD3E4E2458755855A6D4094'

if ($isArm64) {
    $pkgUrl = "https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V$version/Setup-arm64.msi"
    $pkgHash = 'A67A1CA0C46AA48A6D0BC0B64D61DF78DB7843B7A2D2C31D098FB2AF606CEF7E'
}

# Chocolatey's helpers take one installer for 32-bit and one for 64-bit Windows, and none for
# ARM64, so the 64-bit slot carries whichever installer was chosen above.
$packageArgs = @{
  packageName    = $packageName
  fileType       = 'msi'
  url64bit       = $pkgUrl
  checksum64     = $pkgHash
  checksumType64 = 'sha256'
  silentArgs     = '/qn /norestart'
  validExitCodes = @(0, 3010, 1641)
}

# Told nothing, the installer installs for the current user, next to an app that is installed for
# all users. That one is to be upgraded instead.
if (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MSI:FluentTaskScheduler') {
    $packageArgs.silentArgs += ' ALLUSERS=1 MSIINSTALLPERUSER=""'
}

Install-ChocolateyPackage @packageArgs
