<#
.SYNOPSIS
    下載並解壓 FFXIV 繁中服（API 13 / 7.30）Dalamud CI 參考組件，供本機建置與打包使用。
#>
param(
    [string]$Tag = "dalamud-pin-v7.30.0.1",
    [string]$AssetName = "dalamud-api13-net9.zip",
    [string]$TargetDir = ""
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = Join-Path $repoRoot ".tools\dalamud-api13"
}

$downloadUrl = "https://github.com/ffxiv-tc-port/Dalamud/releases/download/$Tag/$AssetName"
$zipPath = Join-Path $repoRoot ".tools\$AssetName"

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $zipPath) | Out-Null

if (Test-Path (Join-Path $TargetDir "Dalamud.dll")) {
    Write-Host "已偵測到現有的繁中服 Dalamud API 13 參考組件：$TargetDir" -ForegroundColor Green
    exit 0
}

Write-Host "正在從 ffxiv-tc-port/Dalamud 下載 $Tag / $AssetName ..." -ForegroundColor Cyan
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$webClient = New-Object System.Net.WebClient
$webClient.Headers.Add("User-Agent", "HousePlayerList-BuildSetup")
try {
    $webClient.DownloadFile($downloadUrl, $zipPath)
} finally {
    $webClient.Dispose()
}

if (Test-Path $TargetDir) {
    Remove-Item -Path $TargetDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null

Write-Host "正在解壓縮至 $TargetDir ..." -ForegroundColor Cyan
Expand-Archive -Path $zipPath -DestinationPath $TargetDir -Force

# 若壓縮檔內層多包了一層目錄，將核心 DLL 所在目錄上移或自動定位
if (-not (Test-Path (Join-Path $TargetDir "Dalamud.dll"))) {
    $dll = Get-ChildItem -Path $TargetDir -Recurse -Filter "Dalamud.dll" | Select-Object -First 1
    if ($null -eq $dll) {
        throw "解壓完成後找不到 Dalamud.dll，請確認下載的檔案是否正確。"
    }
    $innerDir = $dll.Directory.FullName
    Get-ChildItem -Path $innerDir -Force | ForEach-Object {
        Move-Item -Path $_.FullName -Destination $TargetDir -Force
    }
}

Remove-Item -Path $zipPath -Force -ErrorAction SilentlyContinue
Write-Host "完成！繁中服 Dalamud API 13 參考組件已備妥於：$TargetDir" -ForegroundColor Green
