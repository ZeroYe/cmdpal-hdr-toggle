[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",

    [ValidateSet("x64", "ARM64")]
    [string]$Platform = "x64"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "HdrToggleExtension\HdrToggleExtension.csproj"
$rid = if ($Platform -eq "ARM64") { "win-arm64" } else { "win-x64" }

Write-Host "[1/4] 停止旧的扩展进程（如正在运行）..." -ForegroundColor Cyan
Get-Process -Name "HdrToggleExtension" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

Write-Host "[2/4] 编译项目 ($Configuration | $Platform)..." -ForegroundColor Cyan
dotnet build $projectPath -c $Configuration -p:Platform=$Platform
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build 失败，退出码: $LASTEXITCODE"
}

$outputDir = Join-Path $repoRoot "HdrToggleExtension\bin\$Platform\$Configuration\net10.0-windows10.0.26100.0\$rid"
$manifestPath = Join-Path $outputDir "AppxManifest.xml"
if (-not (Test-Path $manifestPath)) {
    throw "未找到生成的清单文件: $manifestPath"
}

# 确保 Public 目录存在以匹配 AppExtension PublicFolder="Public"
$publicDir = Join-Path $outputDir "Public"
if (-not (Test-Path $publicDir)) {
    New-Item -ItemType Directory -Path $publicDir -Force | Out-Null
}

Write-Host "[3/4] 移除已安装的旧版包（如有）..." -ForegroundColor Cyan
$existing = Get-AppxPackage -Name "ZeroYe.HdrToggleForCommandPalette" -ErrorAction SilentlyContinue
if ($existing) {
    $existing | Remove-AppxPackage
}

Write-Host "[4/4] 以开发模式注册 AppxManifest 到本机..." -ForegroundColor Cyan
Add-AppxPackage -Register $manifestPath -ForceApplicationShutdown

$installed = Get-AppxPackage -Name "ZeroYe.HdrToggleForCommandPalette"
Write-Host ""
Write-Host "部署成功！" -ForegroundColor Green
Write-Host "  PackageFullName : $($installed.PackageFullName)"
Write-Host "  InstallLocation : $($installed.InstallLocation)"
Write-Host ""
Write-Host "下一步：打开 PowerToys Command Palette (默认 Win + Alt + Space)，输入 Reload 并选择 'Reload Command Palette extensions'。" -ForegroundColor Yellow
