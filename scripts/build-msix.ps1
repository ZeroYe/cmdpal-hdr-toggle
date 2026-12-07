[CmdletBinding()]
param(
    [ValidateSet("x64", "ARM64")]
    [string]$Platform = "x64",

    [switch]$SkipSign
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "HdrToggleExtension\HdrToggleExtension.csproj"
$packagesOutDir = Join-Path $repoRoot "AppPackages\$Platform\"
$publisher = "CN=ZeroYe"

Write-Host "[1/3] 停止旧的扩展进程（如正在运行）..." -ForegroundColor Cyan
Get-Process -Name "HdrToggleExtension" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

if (Test-Path $packagesOutDir) {
    Remove-Item -Path $packagesOutDir -Recurse -Force
}
New-Item -ItemType Directory -Path $packagesOutDir -Force | Out-Null

Write-Host "[2/3] 构建 Release MSIX 安装包 ($Platform)..." -ForegroundColor Cyan
dotnet build $projectPath `
    -c Release `
    -p:Platform=$Platform `
    -p:GenerateAppxPackageOnBuild=true `
    -p:AppxPackageSigningEnabled=false `
    -p:UapAppxPackageBuildMode=SideloadOnly `
    -p:AppxPackageDir="$packagesOutDir"

if ($LASTEXITCODE -ne 0) {
    throw "MSIX 构建失败，退出码: $LASTEXITCODE"
}

$msixFile = Get-ChildItem -Path $packagesOutDir -Recurse -Filter "*.msix" | Select-Object -First 1
if (-not $msixFile) {
    throw "未在 $packagesOutDir 中找到生成的 .msix 文件"
}

if (-not $SkipSign) {
    Write-Host "[3/3] 使用自签名证书对 MSIX 进行签名..." -ForegroundColor Cyan

    $signtool = Get-ChildItem -Path (Join-Path $env:USERPROFILE ".nuget\packages\microsoft.windows.sdk.buildtools") `
        -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like "*\x64\signtool.exe" } |
        Sort-Object FullName -Descending |
        Select-Object -First 1

    if (-not $signtool) {
        $signtool = Get-ChildItem -Path "C:\Program Files (x86)\Windows Kits\10\bin" `
            -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -like "*\x64\signtool.exe" } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
    }

    if (-not $signtool) {
        throw "未找到 signtool.exe，请先执行一次 dotnet restore 或安装 Windows SDK。"
    }

    $cert = Get-ChildItem -Path Cert:\CurrentUser\My |
        Where-Object {
            $_.Subject -eq $publisher -and
            $_.HasPrivateKey -and
            $_.NotAfter -gt (Get-Date).AddDays(7) -and
            ($_.EnhancedKeyUsageList.ObjectId -contains "1.3.6.1.5.5.7.3.3")
        } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1

    if (-not $cert) {
        Write-Host "  未找到现有的 $publisher 代码签名证书，正在 CurrentUser\My 中自动创建自签名证书..." -ForegroundColor DarkCyan
        $cert = New-SelfSignedCertificate `
            -Type Custom `
            -Subject $publisher `
            -FriendlyName "ZeroYe HDR Toggle Extension Dev Signing" `
            -KeyUsage DigitalSignature `
            -CertStoreLocation "Cert:\CurrentUser\My" `
            -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") `
            -NotAfter (Get-Date).AddYears(3)
    }

    $cerOutPath = Join-Path $msixFile.DirectoryName "ZeroYe-HdrToggle.cer"
    Export-Certificate -Cert $cert -FilePath $cerOutPath -Force | Out-Null

    & $signtool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint $msixFile.FullName
    if ($LASTEXITCODE -ne 0) {
        throw "signtool 签名失败，退出码: $LASTEXITCODE"
    }

    Write-Host ""
    Write-Host "MSIX 打包并签名成功！" -ForegroundColor Green
    Write-Host "  MSIX 安装包 : $($msixFile.FullName)"
    Write-Host "  公钥证书    : $cerOutPath"
    Write-Host "  签名指纹    : $($cert.Thumbprint)"
}
else {
    Write-Host ""
    Write-Host "未签名 MSIX 打包成功！" -ForegroundColor Green
    Write-Host "  MSIX 安装包 : $($msixFile.FullName)"
}
