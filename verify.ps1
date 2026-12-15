$ErrorActionPreference = 'Stop'
$exe = 'JSPhotoSelect-1.0.0-win-x64-Setup.exe'
if ((Get-FileHash $exe).Hash -ne ((Get-Content SHA256SUMS.txt) -split ' ')[0]) { throw 'hash mismatch' }
$dir = "$env:LOCALAPPDATA\Programs\JSPhotoSelect"
$data = "$env:LOCALAPPDATA\JSPhotoSelect"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\JSPhotoSelect'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'J♡S.lnk'
if ((Test-Path $dir) -or (Test-Path $data)) { throw 'Requires clean runner' }
New-Item -Type Directory $data
Set-Content "$data\test.pending" 'keep'
foreach ($round in 1,2) {
  $p = Start-Process ".\$exe" -ArgumentList '/S' -Wait -PassThru
  if ($p.ExitCode -or !(Test-Path $link) -or (Get-ItemProperty $key).UninstallString -ne ('"'+$dir+'\Uninstall.exe"')) { throw 'install' }
  $p = Start-Process "$dir\JSPhotoSelect.exe" -ArgumentList '--smoke' -PassThru
  if (!$p.WaitForExit(30000) -or $p.ExitCode) { throw 'WPF' }
  if ($round -eq 1) {
    $lock = [IO.File]::OpenRead("$dir\JSPhotoSelect.exe")
    try {
      $p = Start-Process "$dir\Uninstall.exe" -ArgumentList '/S' -Wait -PassThru
      if (!(Test-Path $key) -or !(Test-Path "$dir\Uninstall.exe")) { throw 'lost retry' }
    } finally { $lock.Dispose() }
  }
  $p = Start-Process "$dir\Uninstall.exe" -ArgumentList '/S' -Wait -PassThru
  Start-Sleep 2
  if ((Test-Path $dir) -or (Test-Path $link) -or (Test-Path $key) -or (Get-Content "$data\test.pending") -ne 'keep') { throw 'cleanup' }
  Write-Host "PASS install smoke uninstall data preservation $round"
}
