<#
.SYNOPSIS
  Builds a WinSpace release: runs the tests, publishes a build for the .NET 10 Desktop Runtime, and makes
  artifacts\WinSpace-Setup-<version>.exe (installer) and artifacts\WinSpace-<version>-portable.zip.

.EXAMPLE
  .\build-release.ps1              # version from the latest release tag (v1.2.0 -> 1.2.0)
  .\build-release.ps1 -Version 1.2.0
  .\build-release.ps1 -SkipTests

  Needs: the .NET 10 SDK and Inno Setup 6 (https://jrsoftware.org/isinfo.php).
  Grammar checks need src\WinSpace.App\Tools\harper-ls.exe (see THIRD-PARTY-NOTICES.md); without it the
  release still builds, with grammar checks off.
#>
param(
    [string]$Version,
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'src\WinSpace.App\WinSpace.App.csproj'
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'

function Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }

if (-not $Version) {
    # Releases get their version from the workflow (go-semantic-release); a local build uses the latest release tag.
    $tag = git -C $root describe --tags --abbrev=0 --match 'v[0-9]*' 2>$null
    if (-not $tag) { throw 'No release tag (like v1.2.0) found: pass -Version 1.2.3.' }
    $Version = "$tag".TrimStart('v')
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3, not '$Version'." }

$iscc = @(
    (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source,
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Install it from https://jrsoftware.org/isinfo.php' }
if (-not (Test-Path (Join-Path $root 'src\WinSpace.App\Tools\harper-ls.exe'))) {
    Write-Warning 'Tools\harper-ls.exe is missing: this release will have grammar checks off.'
}

if (-not $SkipTests) {
    Step 'Tests'
    dotnet test (Join-Path $root 'tests\WinSpace.Tests') -c Release --nologo -v q
    if ($LASTEXITCODE) { throw 'Tests failed.' }
}

Step "Publish $Version (win-x64, on the .NET 10 Desktop Runtime)"
Remove-Item $publish -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $project -c Release -o $publish --nologo -v q -p:Version=$Version
if ($LASTEXITCODE) { throw 'Publish failed.' }
$fileVersion = (Get-Item (Join-Path $publish 'WinSpace.exe')).VersionInfo.FileVersion
if (-not $fileVersion.StartsWith($Version)) { throw "WinSpace.exe says $fileVersion, expected $Version." }

Step 'Portable zip'
$zip = Join-Path $artifacts "WinSpace-$Version-portable.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root 'README.md'), (Join-Path $root 'THIRD-PARTY-NOTICES.md'), (Join-Path $root 'LICENSE') $publish
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip -CompressionLevel Optimal

Step 'Installer'
& $iscc /Q "/DAppVersion=$Version" "/DPublishDir=$publish" "/DOutputDir=$artifacts" (Join-Path $root 'installer\WinSpace.iss')
if ($LASTEXITCODE) { throw 'Installer build failed.' }

$setup = Join-Path $artifacts "WinSpace-Setup-$Version.exe"
Step 'Done'
foreach ($f in $setup, $zip) {
    $hash = (Get-FileHash $f -Algorithm SHA256).Hash
    '{0}  {1,6:N1} MB  SHA256 {2}' -f (Split-Path $f -Leaf), ((Get-Item $f).Length / 1MB), $hash
}
