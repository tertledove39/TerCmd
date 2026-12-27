param(
    [string]$ShortcutName = 'TerCmd 唤出'
)

# Creates a desktop shortcut that launches (or summons) the resident TerCmd overlay.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$installed = Join-Path $env:LOCALAPPDATA 'Programs\TerCmd\TerCmd.Shell.exe'
$dev = Join-Path $root 'src\TerCmd.Shell\bin\Debug\net10.0-windows\TerCmd.Shell.exe'
$exe = if (Test-Path $installed) { $installed } else { $dev }
if (-not (Test-Path $exe)) {
    throw "未找到 $exe，请先运行 .\scripts\run.ps1 构建一次"
}

$desktop = [Environment]::GetFolderPath('Desktop')
$link = Join-Path $desktop ($ShortcutName + '.lnk')

$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($link)
$shortcut.TargetPath = $exe
$shortcut.Arguments = ''
$shortcut.WorkingDirectory = Split-Path $exe
$shortcut.Description = 'TerCmd：唤出 AI 增强命令行台'
$shortcut.IconLocation = "$exe,0"
$shortcut.Save()

Write-Host "已创建快捷方式：$link"
