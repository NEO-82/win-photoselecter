$ErrorActionPreference='Stop'
$root=Join-Path $env:RUNNER_TEMP 'JSGallery'
foreach ($dir in 'documents','mixed','raw100','raw5000','captures') { New-Item -ItemType Directory -Path "$root/$dir" | Out-Null }
foreach ($dir in 'documents','mixed') {
    New-Item -ItemType Directory -Path "$root/$dir/Folder" | Out-Null
    foreach ($file in 'notes.txt','archive.zip','settings.json','metadata.xmp') { Set-Content "$root/$dir/$file" 'example' }
}
$origin='https://raw.githubusercontent.com/drewnoakes/metadata-extractor-images/7b56b649039c57903bcd5cbe9846ab81eb518ec4/arw'
$hashes=@('87a502c37ea76d1128aa5773356142951a2249f9797e1ddad4d817d42cf5cc15','9b01e699daab4cd2a457c7e6fec206d4d907e9cbfc3464944dca38b547cb086f')
foreach ($n in 3,4) {
    $path="$root/mixed/Sony-A7M$n.arw"
    Write-Host "::notice::Downloading M$n"
    Invoke-WebRequest "$origin/Sony%20ILCE-7M$n%20(A7M$n).$(if ($n -eq 3){'arw'}else{'ARW'})" -OutFile $path
    if ((Get-FileHash $path).Hash -ne $hashes[$n-3]) { throw 'media checksum' }
}
Add-Type 'using System.Runtime.InteropServices; public static class Links { [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] public static extern bool CreateHardLink(string path,string source,System.IntPtr reserved); }'
foreach ($count in 100,5000) {
    for ($index=0;$index -lt $count;$index++) {
        $n=3+$index%2
        $base="$root/base-$count-$([math]::Floor($index/1000))-$n.arw"
        if ($index%1000 -lt 2) { Copy-Item "$root/mixed/Sony-A7M$n.arw" $base }
        if (![Links]::CreateHardLink("$root/raw$count/DSC-$index.arw",$base,[IntPtr]::Zero)) { throw "hard link $index" }
    }
}
Write-Host "::notice::Samples ready"
$p=Start-Process ./out/JSPhotoSelect.exe -RedirectStandardError "$root/captures/stderr.txt" -ArgumentList "--gallery `"$root`"" -PassThru
if (!$p.WaitForExit(180000)) { $p.Kill();throw 'timeout' }
Get-Content "$root/captures/results.txt" -ErrorAction SilentlyContinue | ForEach-Object {Write-Host "::notice::$_"}
if ($p.ExitCode) { Get-Content "$root/captures/stderr.txt" -TotalCount 6 | ForEach-Object { Write-Host "::error::$_" }; Get-Content "$env:TEMP/js-smoke-$($p.Id).log" -ErrorAction SilentlyContinue | ForEach-Object {Write-Host "::error::$_"};throw "gallery $($p.ExitCode)" }
if ((Get-Content "$root/captures/results.txt" -Tail 1) -ne 'PASS') { throw 'no results' }
