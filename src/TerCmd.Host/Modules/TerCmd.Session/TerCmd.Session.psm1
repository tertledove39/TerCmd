# TerCmd.Session - 会话环境工具：tools 探测 / reload-path
# 纯 PowerShell，可直接编辑，无需重新编译 C#。

Set-StrictMode -Version Latest

function script:Get-TerCmdRoot {
    if ($env:TERCMD_ROOT) { return $env:TERCMD_ROOT }
    if ($env:TERCMD_TOOLS) { return (Split-Path -Parent $env:TERCMD_TOOLS) }
    return (Get-Location).ProviderPath
}

function script:Get-TerCmdToolsDir {
    if ($env:TERCMD_TOOLS) { return $env:TERCMD_TOOLS }
    return (Join-Path (Get-TerCmdRoot) 'tools')
}

function script:Get-TerCmdModulesDir {
    if ($env:TERCMD_MODULES) { return $env:TERCMD_MODULES }
    if ($PSScriptRoot) { return (Split-Path -Parent $PSScriptRoot) }
    return $null
}

function script:Get-TerCmdToolVersion {
    param([string]$Exe)
    try {
        $out = & $Exe --version 2>$null
        $code = $LASTEXITCODE
        $first = @($out | Select-Object -First 1)
        if ($code -ne 0 -or $first.Count -eq 0) {
            $out = & $Exe -version 2>$null
            $first = @($out | Select-Object -First 1)
        }
        if ($first.Count -gt 0 -and $first[0]) { return ([string]$first[0]).Trim() }
    }
    catch { }
    return '-'
}

function tools {
    <#
    .SYNOPSIS
    探测批处理常用外部工具（先查 tools 目录，再查 PATH），并显示工具目录位置。
    .EXAMPLE
    tools
    tools -Detailed   # 额外显示版本号
    #>
    [CmdletBinding()]
    param([switch]$Detailed)

    $toolsDir = Get-TerCmdToolsDir
    $catalog = @(
        @{ Name = 'magick'; Hint = 'ImageMagick：winget install ImageMagick.ImageMagick' }
        @{ Name = 'ffmpeg'; Hint = 'FFmpeg：winget install Gyan.FFmpeg' }
        @{ Name = 'ffprobe'; Hint = 'FFmpeg：winget install Gyan.FFmpeg' }
        @{ Name = 'oxipng'; Hint = 'oxipng：winget install Shssoichiro.Oxipng' }
        @{ Name = 'jpegoptim'; Hint = 'jpegoptim：下载便携版放入 tools\\' }
        @{ Name = 'cwebp'; Hint = 'cwebp：下载 libwebp 便携版（cwebp.exe）放入 tools\\' }
        @{ Name = 'exiftool'; Hint = 'ExifTool：winget install OliverBetz.ExifTool' }
        @{ Name = 'pandoc'; Hint = 'Pandoc：winget install JohnMacFarlane.Pandoc' }
        @{ Name = 'pdfcpu'; Hint = 'pdfcpu：winget install PDFcpu.PDFcpu' }
        @{ Name = 'qpdf'; Hint = 'qpdf：下载便携版放入 tools\\（或 winget install qpdf.qpdf）' }
        @{ Name = 'pdfinfo'; Hint = 'Poppler：下载 Poppler for Windows 便携版放入 tools\\' }
        @{ Name = 'pdftotext'; Hint = 'Poppler：下载 Poppler for Windows 便携版放入 tools\\' }
        @{ Name = 'pdftoppm'; Hint = 'Poppler：下载 Poppler for Windows 便携版放入 tools\\' }
        @{ Name = '7z'; Hint = '7-Zip：winget install 7zip.7zip' }
        @{ Name = 'rg'; Hint = 'ripgrep：winget install BurntSushi.ripgrep.MSVC' }
        @{ Name = 'fd'; Hint = 'fd：winget install sharkdp.fd' }
        @{ Name = 'jq'; Hint = 'jq：winget install jqlang.jq' }
        @{ Name = 'mlr'; Hint = 'Miller：winget search miller（或下载 mlr.exe 放入 tools\\）' }
        @{ Name = 'yt-dlp'; Hint = 'yt-dlp：winget install yt-dlp.yt-dlp' }
        @{ Name = 'aria2c'; Hint = 'aria2：winget install aria2.aria2' }
        @{ Name = 'python'; Hint = 'Python' }
        @{ Name = 'node'; Hint = 'Node.js' }
        @{ Name = 'git'; Hint = 'Git' }
        @{ Name = 'pwsh'; Hint = 'PowerShell 7' }
    )

    foreach ($entry in $catalog) {
        $cmd = Get-Command -Name $entry.Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        [PSCustomObject]@{
            工具     = $entry.Name
            状态     = if ($cmd) { '已找到' } else { '缺失' }
            路径     = if ($cmd) { $cmd.Source } else { '-' }
            版本     = if ($Detailed -and $cmd) { Get-TerCmdToolVersion -Exe $cmd.Source } else { '-' }
            安装提示 = if ($cmd) { '' } else { $entry.Hint }
        }
    }

    $extra = @()
    if (Test-Path -LiteralPath $toolsDir) {
        $extra = @(Get-ChildItem -LiteralPath $toolsDir -File -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
    }
    Write-Information ("工具目录：{0}（{1} 个文件）· 缺失工具可把便携版放进该目录后执行 reload-path" -f $toolsDir, $extra.Count) -InformationAction Continue
}

function reload-path {
    <#
    .SYNOPSIS
    刷新 PATH（把 tools 目录放到最前）并重新加载内置模块，随后报告可用工具。
    .EXAMPLE
    reload-path
    #>
    [CmdletBinding()]
    param()

    $toolsDir = Get-TerCmdToolsDir
    try { New-Item -ItemType Directory -Force -Path $toolsDir | Out-Null } catch { }

    $parts = [System.Collections.Generic.List[string]]::new()
    $rawPaths = [System.Collections.Generic.List[string]]::new()
    $rawPaths.Add($toolsDir)
    if ($env:PATH) { foreach ($p in ($env:PATH -split ';')) { $rawPaths.Add($p) } }
    foreach ($scope in @('Machine', 'User')) {
        try {
            $registryPath = [Environment]::GetEnvironmentVariable('Path', $scope)
            if ($registryPath) { foreach ($p in ($registryPath -split ';')) { $rawPaths.Add($p) } }
        }
        catch { }
    }
    foreach ($p in $rawPaths) {
        $t = if ($null -eq $p) { '' } else { $p.Trim() }
        if (-not $t) { continue }
        $exists = $false
        foreach ($x in $parts) { if ($x -ieq $t) { $exists = $true; break } }
        if (-not $exists) { $parts.Add($t) }
    }
    $env:PATH = ($parts -join ';')

    $modulesDir = Get-TerCmdModulesDir
    $reloaded = [System.Collections.Generic.List[string]]::new()
    if ($modulesDir -and (Test-Path -LiteralPath $modulesDir)) {
        $mp = [System.Collections.Generic.List[string]]::new()
        if ($env:PSModulePath) {
            foreach ($p in ($env:PSModulePath -split ';')) {
                if ($p -and -not ($mp -contains $p)) { $mp.Add($p) }
            }
        }
        $hasModulesDir = $false
        foreach ($x in $mp) { if ($x -ieq $modulesDir) { $hasModulesDir = $true; break } }
        if (-not $hasModulesDir) { $mp.Insert(0, $modulesDir) }
        $env:PSModulePath = ($mp -join ';')

        foreach ($m in @('TerCmd.Common', 'TerCmd.Batch', 'TerCmd.Media', 'TerCmd.Photo', 'TerCmd.Doc', 'TerCmd.Data', 'TerCmd.Net', 'TerCmd.Search', 'TerCmd.Text', 'TerCmd.Session')) {
            $psd1 = Join-Path $modulesDir "$m\$m.psd1"
            if (Test-Path -LiteralPath $psd1) {
                try {
                    Import-Module -Name $psd1 -Force -DisableNameChecking -ErrorAction Stop
                    $reloaded.Add($m)
                }
                catch {
                    Write-Warning "重新加载模块 $m 失败：$($_.Exception.Message)"
                }
            }
        }
    }

    $found = @(foreach ($n in @('magick', 'ffmpeg', 'ffprobe', 'oxipng', 'jpegoptim', 'cwebp', 'exiftool', 'pandoc', 'pdfcpu', 'qpdf', 'pdfinfo', 'pdftotext', 'pdftoppm', '7z', 'rg', 'fd', 'jq', 'mlr', 'yt-dlp', 'aria2c')) {
        if (Get-Command -Name $n -CommandType Application -ErrorAction SilentlyContinue) { $n }
    })

    [PSCustomObject]@{ 步骤 = 'PATH 已刷新'; 结果 = "$($parts.Count) 项（tools 目录优先）" }
    [PSCustomObject]@{ 步骤 = '工具目录'; 结果 = $toolsDir }
    [PSCustomObject]@{ 步骤 = '重新加载模块'; 结果 = if ($reloaded.Count -gt 0) { $reloaded -join ', ' } else { '(无)' } }
    [PSCustomObject]@{ 步骤 = '可用工具'; 结果 = if ($found.Count -gt 0) { $found -join ', ' } else { '(未检测到批处理外部工具)' } }
}

function script:Format-CliArg {
    param([string]$Value)
    if ($null -eq $Value) { return '""' }
    if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }
    return $Value
}

function term {
    <#
    .SYNOPSIS
    在新的系统终端窗口（Windows Terminal）中运行命令：vim / nvim / less / htop / python / ssh 等交互式程序。
    .EXAMPLE
    term vim README.md
    term nvim .
    term python
    term pwsh
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromRemainingArguments = $true)][string[]]$Command
    )
    if ($null -eq $Command -or $Command.Count -eq 0) {
        Write-Error '用法：term <命令> [参数...]，例如 term vim README.md'
        return
    }

    $cwd = (Get-Location).ProviderPath
    $exeName = $Command[0]
    $resolved = Get-Command -Name $exeName -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $resolved -and -not (Test-Path -LiteralPath $exeName)) {
        $hint = switch ($exeName.ToLowerInvariant()) {
            'vim' { 'winget install vim.vim' }
            'nvim' { 'winget install Neovim.Neovim' }
            'nano' { '把 nano.exe 放入软件目录 tools\ 后执行 reload-path' }
            'htop' { '把 htop 便携版放入软件目录 tools\ 后执行 reload-path' }
            default { '用 winget search <名字> 查找安装，或把便携版放入软件目录 tools\ 后执行 reload-path' }
        }
        throw "未找到程序 '$exeName'。推荐：$hint。"
    }

    $exePath = if ($resolved) { $resolved.Source } else { (Resolve-Path -LiteralPath $exeName).ProviderPath }
    $rest = @($Command | Select-Object -Skip 1)
    $wt = Get-Command -Name 'wt' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($wt) {
        $argLine = (@('-d', (Format-CliArg $cwd), (Format-CliArg $exePath)) + ($rest | ForEach-Object { Format-CliArg $_ })) -join ' '
        Start-Process -FilePath $wt.Source -ArgumentList $argLine | Out-Null
    }
    else {
        $argText = ($rest | ForEach-Object { Format-CliArg $_ }) -join ' '
        Start-Process -FilePath $exePath -ArgumentList $argText -WorkingDirectory $cwd
    }

    $esc = [char]27
    Write-Output ($esc + "[36m已在终端窗口运行：" + $esc + "[0m" + ($Command -join ' ') + "  （目录：$cwd）")
}

function vim {
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$Rest)
    term vim @Rest
}

function vi {
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$Rest)
    term vim @Rest
}

function nvim {
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$Rest)
    term nvim @Rest
}

function script:Resolve-EditorPaths {
    param([string[]]$Paths, [switch]$MustExist)
    $cwd = (Get-Location).ProviderPath
    $fulls = [System.Collections.Generic.List[string]]::new()
    foreach ($p in @($Paths)) {
        if ([string]::IsNullOrWhiteSpace($p)) { continue }
        $full = if ([System.IO.Path]::IsPathRooted($p)) { $p } else { Join-Path $cwd $p }
        if ($MustExist -and -not (Test-Path -LiteralPath $full)) {
            Write-Error "找不到文件：$p"
            continue
        }
        $fulls.Add([System.IO.Path]::GetFullPath($full))
    }
    return $fulls.ToArray()
}

function notepad {
    <#
    .SYNOPSIS
    用记事本打开文件（不阻塞终端）；例：notepad notes.txt；不带参数则打开空记事本。
    #>
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$Path)
    $exe = Get-Command -Name 'notepad.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $exe) { throw '未找到 notepad.exe。' }
    $fulls = Resolve-EditorPaths -Paths $Path -MustExist
    $argLine = ($fulls | ForEach-Object { Format-CliArg $_ }) -join ' '
    Start-Process -FilePath $exe.Source -ArgumentList $argLine
}

function gvim {
    <#
    .SYNOPSIS
    用图形版 Vim（gVim）打开文件（不阻塞终端）；例：gvim notes.md；不带参数则打开空白 gVim。
    #>
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromRemainingArguments = $true)][string[]]$Path)
    $exe = Get-Command -Name 'gvim.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $exe) { throw '未找到 gvim.exe。请安装：winget install vim.vim' }
    $fulls = Resolve-EditorPaths -Paths $Path
    $argLine = ($fulls | ForEach-Object { Format-CliArg $_ }) -join ' '
    Start-Process -FilePath $exe.Source -ArgumentList $argLine
}

Export-ModuleMember -Function @('tools', 'reload-path', 'term', 'vim', 'vi', 'nvim', 'notepad', 'gvim')
