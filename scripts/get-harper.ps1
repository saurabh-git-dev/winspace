<#
  Puts the Harper grammar checker (harper-ls v3.4.0, official Windows build) where the build picks it up:
  src\WinSpace.App\Tools\harper-ls.exe. Both the download and the program inside are checked against fixed
  checksums; a file that's there already is checked too. See THIRD-PARTY-NOTICES.md.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root 'src\WinSpace.App\Tools\harper-ls.exe'
$zipHash = '07B1EED553827CC98483B7FC15DA018EE76BD357B977AB04F3C07D9DE820EDE9'
$exeHash = 'B4AA68943DE8C0B8FCB71D62C2D45960753EFC23E83DC6C612E6A6784F2CED3D'

if ((Test-Path $target) -and (Get-FileHash $target -Algorithm SHA256).Hash -eq $exeHash) {
    Write-Host 'harper-ls.exe is there already and checks out.'
    return
}

$work = Join-Path ([IO.Path]::GetTempPath()) ("harper-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $zip = Join-Path $work 'harper.zip'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/Automattic/harper/releases/download/v3.4.0/harper-ls-x86_64-pc-windows-msvc.zip' -OutFile $zip
    if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $zipHash) { throw 'The Harper download is not the expected file.' }
    Expand-Archive -Path $zip -DestinationPath (Join-Path $work 'x')
    $exe = Get-ChildItem (Join-Path $work 'x') -Recurse -Filter 'harper-ls.exe' | Select-Object -First 1
    if (-not $exe -or (Get-FileHash $exe.FullName -Algorithm SHA256).Hash -ne $exeHash) { throw 'harper-ls.exe in the download is not the expected file.' }
    New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
    Copy-Item $exe.FullName $target -Force
    Write-Host "harper-ls.exe checked and placed in $(Split-Path $target)."
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
