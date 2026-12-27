# TerCmd.Net - 内置下载（aria2c 批量下载 / yt-dlp 视频音频下载）
# 约定：默认只输出预览表格（列出 URL、目标目录、模式），加 -Apply 才真正下载。

Set-StrictMode -Version Latest

$script:Aria2Hint = 'winget install aria2.aria2'
$script:YtDlpHint = 'winget install yt-dlp.yt-dlp'

function net-download {
    <#
    .SYNOPSIS
    用 aria2c 批量下载 URL 到大文件目录（默认预览，加 -Apply 下载）。
    .EXAMPLE
    net-download 'https://example.com/a.zip' 'https://example.com/b.zip'
    net-download https://example.com/a.zip -Apply
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][string[]]$Url,
        [string]$OutDir = '_downloads',
        [switch]$Apply
    )
    $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_downloads'
    if (-not $Apply -or $WhatIfPreference) {
        foreach ($link in $Url) {
            [PSCustomObject]@{ 状态 = '预览'; URL = $link; 目标目录 = $destRoot; 工具 = 'aria2c' }
        }
        return
    }

    $aria2 = __tc-tool -Name 'aria2c' -Hint $script:Aria2Hint
    New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
    $urlFile = Join-Path $destRoot ('.tercmd-urls-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.txt')
    try {
        Set-Content -LiteralPath $urlFile -Value $Url -Encoding utf8
        $output = & $aria2 --console-log-level=warn --summary-interval=0 --show-console-readout=false -d $destRoot -i $urlFile 2>&1 | ForEach-Object { [string]$_ }
        $code = $LASTEXITCODE
        foreach ($line in $output) { Write-Output $line }
        [PSCustomObject]@{ 状态 = if ($code -eq 0) { '完成' } else { '失败' }; 数量 = $Url.Count; 目标目录 = $destRoot; 退出码 = $code }
    }
    finally {
        Remove-Item -LiteralPath $urlFile -Force -ErrorAction SilentlyContinue
    }
}

function media-download {
    <#
    .SYNOPSIS
    用 yt-dlp 下载视频/音频（-Audio 仅音频 mp3；-Quality best/1080/720/480；默认预览，加 -Apply 下载）。
    .EXAMPLE
    media-download 'https://example.com/video' -Quality 720
    media-download 'https://example.com/video' -Audio -Apply
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][string[]]$Url,
        [string]$OutDir = '_downloads',
        [switch]$Audio,
        [ValidateSet('best', '1080', '720', '480')][string]$Quality = 'best',
        [switch]$Apply
    )
    $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_downloads'
    $mode = if ($Audio) { '音频(mp3)' } else { "视频($Quality)" }
    if (-not $Apply -or $WhatIfPreference) {
        foreach ($link in $Url) {
            [PSCustomObject]@{ 状态 = '预览'; URL = $link; 模式 = $mode; 目标目录 = $destRoot; 工具 = 'yt-dlp' }
        }
        return
    }

    $ytdlp = __tc-tool -Name 'yt-dlp' -Hint $script:YtDlpHint
    New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
    $ok = 0
    $fail = 0
    foreach ($link in $Url) {
        $args = @('-P', $destRoot, '-o', '%(title)s.%(ext)s', '--newline', '--no-progress')
        if ($Audio) { $args += @('-x', '--audio-format', 'mp3') }
        elseif ($Quality -ne 'best') { $args += @('-f', "bv*[height<=$Quality]+ba/b[height<=$Quality]") }
        $args += $link
        $output = & $ytdlp @args 2>&1 | ForEach-Object { [string]$_ }
        $code = $LASTEXITCODE
        foreach ($line in $output) { Write-Output $line }
        if ($code -eq 0) { $ok++ } else { $fail++ }
    }
    [PSCustomObject]@{ 状态 = if ($fail -eq 0) { '完成' } else { '部分失败' }; 成功 = $ok; 失败 = $fail; 目标目录 = $destRoot }
}

Export-ModuleMember -Function @('net-download', 'media-download')
