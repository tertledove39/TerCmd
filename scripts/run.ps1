param(
    [switch]$NoBuild,
    [switch]$Headless,
    [string]$Script = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$shellOut = Join-Path $root 'src\TerCmd.Shell\bin\Debug\net10.0-windows'
$hostExe = Join-Path $shellOut 'host\TerCmd.Host.exe'
$shellExe = Join-Path $shellOut 'TerCmd.Shell.exe'

if ($Headless) {
    if (-not (Test-Path $hostExe)) {
        throw "未找到后端：$hostExe（先运行 .\scripts\run.ps1 构建一次）"
    }
    if (-not $Script) {
        throw '用法：.\scripts\run.ps1 -Headless -Script "Get-Date"'
    }
    & $hostExe run $Script
    exit $LASTEXITCODE
}

Write-Host '停止旧的 TerCmd 进程…'
Get-Process -ErrorAction SilentlyContinue |
    Where-Object { $_.ProcessName -like 'TerCmd*' } |
    ForEach-Object { $_.Kill(); Write-Host "  killed $($_.ProcessName) ($($_.Id))" }
Start-Sleep -Milliseconds 500

if (-not $NoBuild) {
    Write-Host '构建…'
    dotnet build (Join-Path $root 'TerCmd.slnx') -v q --nologo | Select-Object -Last 5
    if ($LASTEXITCODE -ne 0) {
        throw '构建失败。'
    }
}

if (-not (Test-Path $shellExe)) {
    throw "未找到前端：$shellExe"
}

Write-Host '启动 TerCmd（双击 ~ / Ctrl+Alt+Space 唤出，ESC 隐藏）…'
Start-Process -FilePath $shellExe -WorkingDirectory $shellOut
