# TerCmd.Media - 内置音视频批处理（FFmpeg / ffprobe）
# 约定：默认只输出预览表格，加 -Apply 才真正执行；输出写到新目录，不覆盖原文件。

Set-StrictMode -Version Latest

$script:MediaExtensions = @(
    '.mp4', '.mkv', '.avi', '.mov', '.wmv', '.flv', '.webm', '.m4v', '.mpg', '.mpeg',
    '.ts', '.m2ts', '.mts', '.3gp', '.rmvb', '.rm', '.vob', '.ogv',
    '.mp3', '.wav', '.flac', '.aac', '.ogg', '.oga', '.m4a', '.wma', '.ape', '.opus', '.aiff', '.mid', '.midi', '.dsf', '.dff'
)
$script:FFmpegHint = 'winget install Gyan.FFmpeg'

function media-info {
    <#
    .SYNOPSIS
    读取媒体信息（ffprobe）：时长、分辨率、视频/音频编码、大小、码率。
    #>
    [CmdletBinding()]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [switch]$Recurse
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:MediaExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到媒体文件。'; return }
        $ffprobe = __tc-tool -Name 'ffprobe' -Hint $script:FFmpegHint
        foreach ($file in $files) {
            try {
                $raw = & $ffprobe -v error -print_format json -show_entries 'format=duration,bit_rate:stream=codec_type,codec_name,width,height' -- $file.FullName 2>$null
                $info = ($raw -join "`n") | ConvertFrom-Json
                $v = @($info.streams | Where-Object { $_.codec_type -eq 'video' } | Select-Object -First 1)
                $a = @($info.streams | Where-Object { $_.codec_type -eq 'audio' } | Select-Object -First 1)
                $duration = if ($info.format.duration) { [double]$info.format.duration } else { 0 }
                $resolution = if ($v.Count -gt 0 -and $v[0].width) { "$($v[0].width)x$($v[0].height)" } else { '-' }
                $kbps = if ($info.format.bit_rate) { [Math]::Round([double]$info.format.bit_rate / 1000) } else { 0 }
                [PSCustomObject]@{
                    名称   = $file.Name
                    时长   = __tc-time $duration
                    分辨率 = $resolution
                    视频   = if ($v.Count -gt 0) { [string]$v[0].codec_name } else { '-' }
                    音频   = if ($a.Count -gt 0) { [string]$a[0].codec_name } else { '-' }
                    大小   = __tc-size $file.Length
                    码率   = if ($kbps -gt 0) { "$kbps kbps" } else { '-' }
                    路径   = $file.FullName
                }
            }
            catch {
                [PSCustomObject]@{ 名称 = $file.Name; 时长 = '-'; 分辨率 = '-'; 视频 = '-'; 音频 = '-'; 大小 = __tc-size $file.Length; 码率 = '-'; 路径 = $file.FullName; 错误 = $_.Exception.Message }
            }
        }
    }
}

function media-convert {
    <#
    .SYNOPSIS
    批量转码媒体（-To 目标格式，可选编码/CRF/最大尺寸；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][ValidateSet('mp4', 'mkv', 'webm', 'mov', 'avi', 'm4v', 'ts')][string]$To,
        [Parameter(Position = 1)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateSet('', 'libx264', 'libx265', 'libvpx-vp9', 'libsvtav1', 'copy')][string]$VideoCodec = '',
        [ValidateSet('', 'aac', 'libmp3lame', 'libopus', 'copy')][string]$AudioCodec = '',
        [ValidateRange(0, 51)][int]$Crf = 23,
        [int]$MaxWidth = 0,
        [int]$MaxHeight = 0,
        [string]$OutDir = '_converted',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:MediaExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到媒体文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_converted'
        $videoCodec = if ($VideoCodec) { $VideoCodec } elseif ($To -eq 'webm') { 'libvpx-vp9' } else { 'libx264' }
        $audioCodec = if ($AudioCodec) { $AudioCodec } elseif ($To -eq 'webm') { 'libopus' } else { 'aac' }
        $scale = ''
        if ($MaxWidth -gt 0 -and $MaxHeight -gt 0) { $scale = "scale=$MaxWidth`:$MaxHeight`:force_original_aspect_ratio=decrease" }
        elseif ($MaxWidth -gt 0) { $scale = "scale=$MaxWidth`:-2" }
        elseif ($MaxHeight -gt 0) { $scale = "scale=-2`:$MaxHeight" }
        $summary = "视频=$videoCodec CRF=$Crf 音频=$audioCodec" + $(if ($scale) { " $scale" } else { '' })

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 目标 = (Join-Path $destRoot ($file.BaseName + '.' + $To)); 参数 = $summary }
            }
            return
        }

        $ffmpeg = __tc-tool -Name 'ffmpeg' -Hint $script:FFmpegHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = __tc-unique (Join-Path $destRoot ($file.BaseName + '.' + $To))
            $args = @('-hide_banner', '-loglevel', 'error', '-y', '-i', $file.FullName)
            if ($videoCodec -ne 'copy') {
                $args += @('-c:v', $videoCodec, '-crf', "$Crf")
                if ($videoCodec -eq 'libvpx-vp9') { $args += @('-b:v', '0') }
                if ($scale) { $args += @('-vf', $scale) }
            }
            else { $args += @('-c:v', 'copy') }
            if ($audioCodec -eq 'copy') { $args += @('-c:a', 'copy') } else { $args += @('-c:a', $audioCodec, '-b:a', '128k') }
            $args += $dest
            try {
                $null = & $ffmpeg @args 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "ffmpeg 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest); 大小 = __tc-size (Get-Item -LiteralPath $dest).Length }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message; 大小 = '' } }
        }
    }
}

function media-compress {
    <#
    .SYNOPSIS
    压缩视频体积（默认 H.264 CRF 28 + 最大宽度 1280；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateRange(18, 40)][int]$Crf = 28,
        [int]$MaxWidth = 1280,
        [ValidateSet('mp4', 'mkv', 'webm')][string]$To = 'mp4',
        [string]$OutDir = '_compressed',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:MediaExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到媒体文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_compressed'
        $summary = "CRF=$Crf 最大宽度=$MaxWidth 格式=$To"

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 目标 = (Join-Path $destRoot ($file.BaseName + '.' + $To)); 参数 = $summary }
            }
            return
        }

        $ffmpeg = __tc-tool -Name 'ffmpeg' -Hint $script:FFmpegHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = __tc-unique (Join-Path $destRoot ($file.BaseName + '.' + $To))
            $args = @('-hide_banner', '-loglevel', 'error', '-y', '-i', $file.FullName)
            if ($To -eq 'webm') { $args += @('-c:v', 'libvpx-vp9', '-crf', "$Crf", '-b:v', '0', '-c:a', 'libopus') }
            else { $args += @('-c:v', 'libx264', '-crf', "$Crf", '-preset', 'medium', '-c:a', 'aac', '-b:a', '128k') }
            if ($MaxWidth -gt 0) { $args += @('-vf', "scale=$MaxWidth`:-2") }
            $args += $dest
            try {
                $null = & $ffmpeg @args 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "ffmpeg 退出码 $LASTEXITCODE" }
                $newSize = (Get-Item -LiteralPath $dest).Length
                $ratio = if ($file.Length -gt 0) { '{0:+0;-0;0}%' -f (($newSize - $file.Length) * 100.0 / $file.Length) } else { '-' }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 原大小 = __tc-size $file.Length; 新大小 = __tc-size $newSize; 变化 = $ratio }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 原大小 = __tc-size $file.Length; 新大小 = ''; 变化 = $_.Exception.Message } }
        }
    }
}

function media-audio {
    <#
    .SYNOPSIS
    从音视频中提取音频（-Format mp3/aac/m4a/wav/flac/opus；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][ValidateSet('mp3', 'aac', 'm4a', 'wav', 'flac', 'opus')][string]$Format = 'mp3',
        [Parameter(Position = 1)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$OutDir = '_audio',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:MediaExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到媒体文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_audio'

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 目标 = (Join-Path $destRoot ($file.BaseName + '.' + $Format)); 格式 = $Format }
            }
            return
        }

        $ffmpeg = __tc-tool -Name 'ffmpeg' -Hint $script:FFmpegHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = __tc-unique (Join-Path $destRoot ($file.BaseName + '.' + $Format))
            $codec = switch ($Format) {
                'mp3' { @('-c:a', 'libmp3lame', '-b:a', '192k') }
                'aac' { @('-c:a', 'aac', '-b:a', '192k') }
                'm4a' { @('-c:a', 'aac', '-b:a', '192k') }
                'wav' { @('-c:a', 'pcm_s16le') }
                'flac' { @('-c:a', 'flac') }
                'opus' { @('-c:a', 'libopus', '-b:a', '128k') }
            }
            $args = @('-hide_banner', '-loglevel', 'error', '-y', '-i', $file.FullName, '-vn') + $codec + @($dest)
            try {
                $null = & $ffmpeg @args 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "ffmpeg 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest) }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message } }
        }
    }
}

function media-clip {
    <#
    .SYNOPSIS
    裁剪音视频片段（-Start / -Duration / -End；默认 -c copy 秒切，-Reencode 重新编码；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$Start = '00:00:00',
        [string]$Duration,
        [string]$End,
        [switch]$Reencode,
        [string]$OutDir = '_clips',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        if ([string]::IsNullOrWhiteSpace($Duration) -and [string]::IsNullOrWhiteSpace($End)) {
            Write-Error '需要 -Duration 或 -End 之一。'
            return
        }
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:MediaExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到媒体文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_clips'
        $range = "开始=$Start" + $(if ($Duration) { " 时长=$Duration" } else { " 结束=$End" })

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 目标 = (Join-Path $destRoot ($file.BaseName + '_clip' + $file.Extension)); 区间 = $range; 方式 = if ($Reencode) { '重新编码' } else { '直接复制(copy)' } }
            }
            return
        }

        $ffmpeg = __tc-tool -Name 'ffmpeg' -Hint $script:FFmpegHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = __tc-unique (Join-Path $destRoot ($file.BaseName + '_clip' + $file.Extension))
            $args = @('-hide_banner', '-loglevel', 'error', '-y', '-ss', $Start, '-i', $file.FullName)
            if ($Duration) { $args += @('-t', $Duration) } else { $args += @('-to', $End) }
            if ($Reencode) { $args += @('-c:v', 'libx264', '-crf', '23', '-preset', 'medium', '-c:a', 'aac', '-b:a', '128k') } else { $args += @('-c', 'copy') }
            $args += $dest
            try {
                $null = & $ffmpeg @args 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "ffmpeg 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest) }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message } }
        }
    }
}

function media-gif {
    <#
    .SYNOPSIS
    把视频转成 GIF（默认 12fps、宽 480；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateRange(1, 30)][int]$Fps = 12,
        [int]$Width = 480,
        [string]$Start = '00:00:00',
        [string]$Duration,
        [string]$OutDir = '_gifs',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:MediaExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到媒体文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_gifs'
        $filter = "fps=$Fps,scale=$Width`:-1:flags=lanczos,split[s0][s1];[s0]palettegen[p];[s1][p]paletteuse"

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 目标 = (Join-Path $destRoot ($file.BaseName + '.gif')); 参数 = "fps=$Fps 宽=$Width 开始=$Start" + $(if ($Duration) { " 时长=$Duration" } else { '' }) }
            }
            return
        }

        $ffmpeg = __tc-tool -Name 'ffmpeg' -Hint $script:FFmpegHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = __tc-unique (Join-Path $destRoot ($file.BaseName + '.gif'))
            $args = @('-hide_banner', '-loglevel', 'error', '-y')
            if ($Start -and $Start -ne '00:00:00') { $args += @('-ss', $Start) }
            $args += @('-i', $file.FullName)
            if ($Duration) { $args += @('-t', $Duration) }
            $args += @('-vf', $filter, '-loop', '0', $dest)
            try {
                $null = & $ffmpeg @args 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "ffmpeg 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest); 大小 = __tc-size (Get-Item -LiteralPath $dest).Length }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message; 大小 = '' } }
        }
    }
}

function media-frame {
    <#
    .SYNOPSIS
    视频截帧：-Time 截单帧；或 -Every <秒> 按间隔截取 -Count 帧（默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$Time = '00:00:01',
        [double]$Every = 0,
        [int]$Count = 10,
        [ValidateSet('png', 'jpg')][string]$Format = 'png',
        [int]$Width = 0,
        [string]$OutDir = '_frames',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:MediaExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到媒体文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_frames'
        $sequence = $Every -gt 0
        $mode = if ($sequence) { "每 $Every 秒一帧，共 $Count 帧" } else { "时间点 $Time 单帧" }

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 目标目录 = $destRoot; 方式 = $mode; 格式 = $Format }
            }
            return
        }

        $ffmpeg = __tc-tool -Name 'ffmpeg' -Hint $script:FFmpegHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            try {
                if ($sequence) {
                    $scaleFilter = if ($Width -gt 0) { "fps=1/$Every,scale=$Width`:-2" } else { "fps=1/$Every" }
                    $pattern = Join-Path $destRoot ($file.BaseName + '_frame_%03d.' + $Format)
                    $null = & $ffmpeg -hide_banner -loglevel error -y -i $file.FullName -vf $scaleFilter -frames:v $Count $pattern 2>&1
                    if ($LASTEXITCODE -ne 0) { throw "ffmpeg 退出码 $LASTEXITCODE" }
                    $made = @(Get-ChildItem -LiteralPath $destRoot -Filter ($file.BaseName + '_frame_*.' + $Format) -ErrorAction SilentlyContinue).Count
                    [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = "$made 帧"; 目录 = $destRoot }
                }
                else {
                    $dest = __tc-unique (Join-Path $destRoot ($file.BaseName + '.' + $Format))
                    $args = @('-hide_banner', '-loglevel', 'error', '-y', '-ss', $Time, '-i', $file.FullName, '-frames:v', '1')
                    if ($Width -gt 0) { $args += @('-vf', "scale=$Width`:-2") }
                    if ($Format -eq 'jpg') { $args += @('-q:v', '2') }
                    $args += $dest
                    $null = & $ffmpeg @args 2>&1
                    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "ffmpeg 退出码 $LASTEXITCODE" }
                    [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest); 目录 = $destRoot }
                }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message; 目录 = $destRoot } }
        }
    }
}

Export-ModuleMember -Function @('media-info', 'media-convert', 'media-compress', 'media-audio', 'media-clip', 'media-gif', 'media-frame')
