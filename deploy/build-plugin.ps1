# Build WeighSense plugin package for linux-x64.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File deploy/build-plugin.ps1
$ErrorActionPreference = "Stop"

$repo = Split-Path -Parent $PSScriptRoot
$srcDir = Join-Path $PSScriptRoot "weighsense"
$distRoot = Join-Path $repo "dist"
$pkgDir = Join-Path $distRoot "weighing-verification"
$appDir = Join-Path $pkgDir "WeighSense"

if (Test-Path $pkgDir) { Remove-Item $pkgDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $appDir | Out-Null

Write-Host "publish linux-x64 ..."
dotnet publish (Join-Path $repo "showData\showData.csproj") `
    -c Release -r linux-x64 --self-contained true -o $appDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

foreach ($name in @("install.sh", "start.sh", "readme.txt")) {
    Copy-Item (Join-Path $srcDir $name) $pkgDir -Force
}

# Config lives directly in the program directory: WeighSense/appsettings.json.
Copy-Item (Join-Path $srcDir "module\*") $appDir -Force
New-Item -ItemType Directory -Force -Path (Join-Path $appDir "data") | Out-Null

$tarPath = Join-Path $distRoot "weighing-verification-linux-x64.tar.gz"
if (Test-Path $tarPath) { Remove-Item $tarPath -Force }
tar -czf $tarPath -C $distRoot "weighing-verification"
if ($LASTEXITCODE -ne 0) { throw "tar failed" }

$sizeMb = [math]::Round((Get-Item $tarPath).Length / 1MB, 1)
Write-Host "package: $tarPath ($sizeMb MB)"
Write-Host "install on device: tar -xzf weighing-verification-linux-x64.tar.gz && sudo bash weighing-verification/install.sh"
