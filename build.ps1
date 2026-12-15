$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
dotnet run --project Checks -c Release
if ($LASTEXITCODE) { throw "Checks failed" }
dotnet publish App -c Release -r win-x64 --self-contained true -o out -warnaserror
if ($LASTEXITCODE) { throw "Build failed" }
$app = Start-Process -FilePath "$PSScriptRoot/out/JSPhotoSelect.exe" -ArgumentList '--smoke' -PassThru
if (!$app.WaitForExit(30000)) { $app.Kill(); throw "WPF did not render within 30 s" }
if ($app.ExitCode -ne 0) { Get-Content "$env:TEMP/js-smoke-$($app.Id).log" -ErrorAction SilentlyContinue;  throw "WPF failed with $($app.ExitCode)" }
Write-Host 'PASS WPF ContentRendered and generated JPEG/PNG viewer'
