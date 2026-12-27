# TerCmd.Batch - 内置图片与文件批处理模块
# 统一规范：支持管道输入（兼容 FileSystemInfo / find 结果 / 路径）、**默认只输出预览表格**（加 -Apply 才真正执行，-WhatIf 亦为预览）、默认不覆盖原文件、单文件失败不中断整批。

Set-StrictMode -Version Latest

$script:ImageExtensions = [System.Collections.Generic.HashSet[string]]::new(
    [string[]]@('.jpg', '.jpeg', '.png', '.webp', '.gif', '.bmp', '.tif', '.tiff', '.avif', '.heic', '.heif', '.jfif', '.ico'),
    [System.StringComparer]::OrdinalIgnoreCase
)

$script:CategoryMap = @{
    '.jpg' = '图片'; '.jpeg' = '图片'; '.png' = '图片'; '.webp' = '图片'; '.gif' = '图片'
    '.bmp' = '图片'; '.svg' = '图片'; '.ico' = '图片'; '.tif' = '图片'; '.tiff' = '图片'
    '.heic' = '图片'; '.heif' = '图片'; '.avif' = '图片'; '.psd' = '图片'; '.jfif' = '图片'
    '.mp4' = '视频'; '.mkv' = '视频'; '.avi' = '视频'; '.mov' = '视频'; '.wmv' = '视频'
    '.flv' = '视频'; '.webm' = '视频'; '.m4v' = '视频'; '.mpg' = '视频'; '.mpeg' = '视频'
    '.mp3' = '音频'; '.wav' = '音频'; '.flac' = '音频'; '.aac' = '音频'; '.ogg' = '音频'
    '.m4a' = '音频'; '.wma' = '音频'; '.opus' = '音频'
    '.pdf' = '文档'; '.doc' = '文档'; '.docx' = '文档'; '.xls' = '文档'; '.xlsx' = '文档'
    '.ppt' = '文档'; '.pptx' = '文档'; '.txt' = '文档'; '.md' = '文档'; '.csv' = '文档'
    '.rtf' = '文档'; '.epub' = '文档'; '.log' = '文档'
    '.zip' = '压缩包'; '.rar' = '压缩包'; '.7z' = '压缩包'; '.tar' = '压缩包'; '.gz' = '压缩包'; '.bz2' = '压缩包'; '.xz' = '压缩包'
    '.exe' = '程序'; '.msi' = '程序'; '.msix' = '程序'; '.appx' = '程序'; '.bat' = '程序'; '.cmd' = '程序'
    '.cs' = '代码'; '.py' = '代码'; '.js' = '代码'; '.ts' = '代码'; '.json' = '代码'; '.xml' = '代码'
    '.yaml' = '代码'; '.yml' = '代码'; '.html' = '代码'; '.css' = '代码'; '.ps1' = '代码'; '.psm1' = '代码'
    '.c' = '代码'; '.cpp' = '代码'; '.h' = '代码'; '.go' = '代码'; '.rs' = '代码'; '.java' = '代码'; '.sql' = '代码'
}

function script:Format-TerCmdSize {
    param([long]$Bytes)
    if ($Bytes -lt 1024) { return "$Bytes B" }
    $units = @('B', 'KB', 'MB', 'GB', 'TB')
    $size = [double]$Bytes
    $i = 0
    while ($size -ge 1024 -and $i -lt $units.Length - 1) {
        $size /= 1024
        $i++
    }
    return ('{0:0.##} {1}' -f $size, $units[$i])
}

function script:Get-TerCmdUniquePath {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        return $Path
    }
    $dir = [System.IO.Path]::GetDirectoryName($Path)
    $base = [System.IO.Path]::GetFileNameWithoutExtension($Path)
    $ext = [System.IO.Path]::GetExtension($Path)
    $i = 1
    while ($true) {
        $candidate = [System.IO.Path]::Combine($dir, "${base}_${i}${ext}")
        if (-not (Test-Path -LiteralPath $candidate)) {
            return $candidate
        }
        $i++
    }
}

function script:Require-TerCmdTool {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$InstallHint
    )
    $cmd = Get-Command -Name $Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $cmd) {
        throw "未找到外部工具 '$Name'。请安装：$InstallHint （也可将便携版放入程序目录的 tools\ 文件夹，或执行 reload-path 刷新环境）"
    }
    return $cmd.Source
}

function script:Resolve-TerCmdItems {
    param(
        [object[]]$InputItems,
        [string]$Path,
        [switch]$Recurse,
        [switch]$ImagesOnly,
        [switch]$IncludeDirectories
    )

    $results = [System.Collections.Generic.List[System.IO.FileSystemInfo]]::new()
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

    $addPath = {
        param([string]$Candidate)
        if ([string]::IsNullOrWhiteSpace($Candidate)) { return }
        if (Test-Path -LiteralPath $Candidate) {
            $item = Get-Item -LiteralPath $Candidate -ErrorAction SilentlyContinue
            if ($null -eq $item) { return }
            if ($item -is [System.IO.DirectoryInfo] -and -not $IncludeDirectories) { return }
            if ($ImagesOnly -and ($item -is [System.IO.DirectoryInfo] -or -not $script:ImageExtensions.Contains($item.Extension))) { return }
            if ($seen.Add($item.FullName)) { $results.Add($item) }
        }
    }

    if ($null -ne $InputItems -and $InputItems.Count -gt 0) {
        foreach ($entry in $InputItems) {
            if ($null -eq $entry) { continue }
            if ($entry -is [System.IO.FileSystemInfo]) {
                if ($entry -is [System.IO.DirectoryInfo] -and -not $IncludeDirectories) { continue }
                if ($ImagesOnly -and ($entry -is [System.IO.DirectoryInfo] -or -not $script:ImageExtensions.Contains($entry.Extension))) { continue }
                if ($seen.Add($entry.FullName)) { $results.Add($entry) }
            }
            elseif ($entry.PSObject.Properties['PSPath']) {
                & $addPath ([string]$entry.PSPath)
            }
            else {
                $raw = [string]$entry
                if ([System.Management.Automation.WildcardPattern]::ContainsWildcardCharacters($raw)) {
                    foreach ($hit in (Get-Item -Path $raw -ErrorAction SilentlyContinue)) {
                        & $addPath $hit.FullName
                    }
                }
                else {
                    & $addPath $raw
                }
            }
        }
        return ,$results.ToArray()
    }

    $targetRoot = if ([string]::IsNullOrWhiteSpace($Path)) { (Get-Location).ProviderPath } else { (Resolve-Path -LiteralPath $Path -ErrorAction Stop).ProviderPath }
    $items = if ($IncludeDirectories) {
        Get-ChildItem -LiteralPath $targetRoot -Recurse:$Recurse -Force:$false -ErrorAction SilentlyContinue
    }
    else {
        Get-ChildItem -LiteralPath $targetRoot -File -Recurse:$Recurse -ErrorAction SilentlyContinue
    }

    foreach ($item in $items) {
        if ($ImagesOnly -and ($item -is [System.IO.DirectoryInfo] -or -not $script:ImageExtensions.Contains($item.Extension))) { continue }
        if ($seen.Add($item.FullName)) { $results.Add($item) }
    }

    return ,$results.ToArray()
}

function script:Resolve-TerCmdOutDir {
    param([string]$OutDir, [string]$DefaultName)
    $raw = if ([string]::IsNullOrWhiteSpace($OutDir)) { Join-Path (Get-Location).ProviderPath $DefaultName } else { $OutDir }
    if (-not [System.IO.Path]::IsPathRooted($raw)) {
        $raw = Join-Path (Get-Location).ProviderPath $raw
    }
    return [System.IO.Path]::GetFullPath($raw)
}

function script:Read-TerCmdImageDimensions {
    param([string]$FilePath)
    $ext = [System.IO.Path]::GetExtension($FilePath).ToLowerInvariant()
    try {
        $fs = [System.IO.File]::OpenRead($FilePath)
        try {
            $br = [System.IO.BinaryReader]::new($fs)
            if ($ext -eq '.png' -and $fs.Length -ge 24) {
                $sig = $br.ReadBytes(8)
                if ($sig[0] -eq 0x89 -and $sig[1] -eq 0x50 -and $sig[2] -eq 0x4E -and $sig[3] -eq 0x47) {
                    $fs.Position = 16
                    $w = $br.ReadBytes(4); $h = $br.ReadBytes(4)
                    $width = ([int]$w[0] -shl 24) -bor ([int]$w[1] -shl 16) -bor ([int]$w[2] -shl 8) -bor [int]$w[3]
                    $height = ([int]$h[0] -shl 24) -bor ([int]$h[1] -shl 16) -bor ([int]$h[2] -shl 8) -bor [int]$h[3]
                    return @{ Width = $width; Height = $height; Format = 'PNG' }
                }
            }
            elseif ($ext -eq '.gif' -and $fs.Length -ge 10) {
                $header = [System.Text.Encoding]::ASCII.GetString($br.ReadBytes(6))
                if ($header -eq 'GIF87a' -or $header -eq 'GIF89a') {
                    return @{ Width = [int]$br.ReadUInt16(); Height = [int]$br.ReadUInt16(); Format = 'GIF' }
                }
            }
            elseif ($ext -eq '.bmp' -and $fs.Length -ge 26) {
                $sig = $br.ReadBytes(2)
                if ($sig[0] -eq 0x42 -and $sig[1] -eq 0x4D) {
                    $fs.Position = 18
                    $width = [Math]::Abs($br.ReadInt32())
                    $height = [Math]::Abs($br.ReadInt32())
                    return @{ Width = $width; Height = $height; Format = 'BMP' }
                }
            }
            elseif (($ext -eq '.jpg' -or $ext -eq '.jpeg' -or $ext -eq '.jfif') -and $fs.Length -ge 4) {
                if ($br.ReadByte() -eq 0xFF -and $br.ReadByte() -eq 0xD8) {
                    while ($fs.Position + 9 -le $fs.Length) {
                        while ($fs.Position -lt $fs.Length -and $br.ReadByte() -ne 0xFF) {}
                        if ($fs.Position -ge $fs.Length) { break }
                        $marker = $br.ReadByte()
                        while ($marker -eq 0xFF -and $fs.Position -lt $fs.Length) { $marker = $br.ReadByte() }
                        if ($marker -in @(0xC0, 0xC1, 0xC2, 0xC3, 0xC5, 0xC6, 0xC7, 0xC9, 0xCA, 0xCB, 0xCD, 0xCE, 0xCF)) {
                            $fs.Position += 3
                            $hb = $br.ReadBytes(2); $wb = $br.ReadBytes(2)
                            $height = ([int]$hb[0] -shl 8) -bor [int]$hb[1]
                            $width = ([int]$wb[0] -shl 8) -bor [int]$wb[1]
                            return @{ Width = $width; Height = $height; Format = 'JPEG' }
                        }
                        if ($marker -in @(0xD8, 0xD9) -or ($marker -ge 0xD0 -and $marker -le 0xD7)) { continue }
                        $lb = $br.ReadBytes(2)
                        $segLen = ($lb[0] -shl 8) -bor $lb[1]
                        if ($segLen -lt 2) { break }
                        $fs.Position += ($segLen - 2)
                    }
                }
            }
            elseif ($ext -eq '.webp' -and $fs.Length -ge 30) {
                $riff = [System.Text.Encoding]::ASCII.GetString($br.ReadBytes(4))
                $null = $br.ReadUInt32()
                $webp = [System.Text.Encoding]::ASCII.GetString($br.ReadBytes(4))
                if ($riff -eq 'RIFF' -and $webp -eq 'WEBP') {
                    $chunk = [System.Text.Encoding]::ASCII.GetString($br.ReadBytes(4))
                    $null = $br.ReadUInt32()
                    if ($chunk -eq 'VP8X') {
                        $null = $br.ReadBytes(4)
                        $wb = $br.ReadBytes(3); $hb = $br.ReadBytes(3)
                        $width = 1 + ([int]$wb[0] -bor ([int]$wb[1] -shl 8) -bor ([int]$wb[2] -shl 16))
                        $height = 1 + ([int]$hb[0] -bor ([int]$hb[1] -shl 8) -bor ([int]$hb[2] -shl 16))
                        return @{ Width = $width; Height = $height; Format = 'WEBP' }
                    }
                    elseif ($chunk -eq 'VP8L') {
                        $null = $br.ReadByte()
                        $bits = $br.ReadUInt32()
                        $width = 1 + ($bits -band 0x3FFF)
                        $height = 1 + (($bits -shr 14) -band 0x3FFF)
                        return @{ Width = $width; Height = $height; Format = 'WEBP' }
                    }
                }
            }
        }
        finally {
            $fs.Dispose()
        }
    }
    catch {
        # fall through to unknown
    }
    return $null
}

# ----------------------------------------------------------------------------
# 图片批处理命令
# ----------------------------------------------------------------------------

function img-info {
    <#
    .SYNOPSIS
    查看图片尺寸、格式与体积（优先使用 magick，缺失时内置解析常见格式 PNG/JPG/GIF/BMP/WebP）。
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
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse -ImagesOnly
        if ($files.Count -eq 0) {
            Write-Output '没有找到图片文件。'
            return
        }

        $magick = Get-Command -Name 'magick' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        foreach ($file in $files) {
            $format = $file.Extension.TrimStart('.').ToUpperInvariant()
            $dims = '-'
            $parsed = Read-TerCmdImageDimensions -FilePath $file.FullName
            if ($null -ne $parsed) {
                $format = $parsed.Format
                $dims = "$($parsed.Width)x$($parsed.Height)"
            }
            elseif ($null -ne $magick) {
                try {
                    $out = & $magick.Source identify -ping -format '%m|%w|%h' -- $file.FullName 2>$null
                    if ($LASTEXITCODE -eq 0 -and $out) {
                        $parts = ($out | Select-Object -First 1).Split('|')
                        if ($parts.Length -ge 3) {
                            $format = $parts[0]
                            $dims = "$($parts[1])x$($parts[2])"
                        }
                    }
                }
                catch { }
            }

            [PSCustomObject]@{
                名称 = $file.Name
                格式 = $format
                尺寸 = $dims
                大小 = Format-TerCmdSize $file.Length
                修改时间 = $file.LastWriteTime.ToString('yyyy/MM/dd HH:mm')
                PSPath = $file.FullName
            }
        }
    }
}

function img-resize {
    <#
    .SYNOPSIS
    批量等比缩放图片（默认只缩不放、输出到 _resized 子目录、不覆盖原文件；默认只预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [int]$MaxWidth = 1920,
        [int]$MaxHeight = 1920,
        [ValidateRange(1, 100)][int]$Quality = 88,
        [string]$OutDir = '_resized',
        [string]$Format,
        [switch]$Recurse,
        [int]$ThrottleLimit = 4,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse -ImagesOnly
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }

        $destRoot = Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_resized'
        $geometry = "${MaxWidth}x${MaxHeight}>"
        $extOverride = if ([string]::IsNullOrWhiteSpace($Format)) { $null } else { '.' + $Format.TrimStart('.').ToLowerInvariant() }

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                $targetExt = if ($extOverride) { $extOverride } else { $file.Extension }
                [PSCustomObject]@{
                    状态 = '预览'
                    原文件 = $file.Name
                    目标 = Join-Path $destRoot ($file.BaseName + $targetExt)
                    缩放 = $geometry
                }
            }
            return
        }

        $magick = Require-TerCmdTool -Name 'magick' -InstallHint 'winget install ImageMagick.ImageMagick'
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null

        $jobs = foreach ($file in $files) {
            $targetExt = if ($extOverride) { $extOverride } else { $file.Extension }
            $dest = Get-TerCmdUniquePath (Join-Path $destRoot ($file.BaseName + $targetExt))
            [PSCustomObject]@{ Src = $file.FullName; Name = $file.Name; OldBytes = $file.Length; Dest = $dest }
        }

        $results = $jobs | ForEach-Object -Parallel {
            $job = $_
            try {
                $null = & $using:magick $job.Src -auto-orient -resize $using:geometry -quality $using:Quality $job.Dest 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $job.Dest)) {
                    throw "magick 退出码 $LASTEXITCODE"
                }
                $newBytes = (Get-Item -LiteralPath $job.Dest).Length
                [PSCustomObject]@{
                    状态 = '成功'
                    文件 = $job.Name
                    原大小 = $job.OldBytes
                    新大小 = $newBytes
                    输出 = $job.Dest
                }
            }
            catch {
                [PSCustomObject]@{
                    状态 = '失败'
                    文件 = $job.Name
                    原大小 = $job.OldBytes
                    新大小 = 0L
                    输出 = $_.Exception.Message
                }
            }
        } -ThrottleLimit ([Math]::Max(1, $ThrottleLimit))

        $ok = @($results | Where-Object 状态 -eq '成功')
        $fail = @($results | Where-Object 状态 -eq '失败')
        foreach ($r in $results) {
            [PSCustomObject]@{
                状态 = $r.状态
                文件 = $r.文件
                原大小 = Format-TerCmdSize $r.原大小
                新大小 = if ($r.状态 -eq '成功') { Format-TerCmdSize $r.新大小 } else { '-' }
                变化 = if ($r.状态 -eq '成功' -and $r.原大小 -gt 0) { '{0:+0.0;-0.0;0.0}%' -f (($r.新大小 - $r.原大小) * 100.0 / $r.原大小) } else { '-' }
                输出 = if ($r.状态 -eq '成功') { [System.IO.Path]::GetFileName($r.输出) } else { $r.输出 }
            }
        }
        Write-Information "完成：成功 $($ok.Count) / 失败 $($fail.Count) · 输出目录：$destRoot" -InformationAction Continue
    }
}

function img-convert {
    <#
    .SYNOPSIS
    批量转换图片格式（如 webp / jpg / png / avif），默认输出到 _converted；默认只预览，加 -Apply 执行。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][string]$To,
        [Parameter(Position = 1)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateRange(1, 100)][int]$Quality = 85,
        [string]$OutDir = '_converted',
        [switch]$Recurse,
        [int]$ThrottleLimit = 4,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $targetFormat = $To.TrimStart('.').ToLowerInvariant()
        @($collected) | img-resize -Path $Path -MaxWidth 99999 -MaxHeight 99999 -Quality $Quality -OutDir $OutDir -Format $targetFormat -Recurse:$Recurse -ThrottleLimit $ThrottleLimit -Apply:$Apply -WhatIf:$WhatIfPreference
    }
}

function img-compress {
    <#
    .SYNOPSIS
    批量压缩图片体积（PNG 优先用 oxipng，其余用 magick；默认输出到 _compressed 不覆盖原文件；默认只预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateRange(1, 100)][int]$Quality = 80,
        [string]$OutDir = '_compressed',
        [switch]$Recurse,
        [int]$ThrottleLimit = 4,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse -ImagesOnly
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }

        $destRoot = Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_compressed'
        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 原大小 = Format-TerCmdSize $file.Length; 目标 = Join-Path $destRoot $file.Name }
            }
            return
        }

        $magickCmd = Get-Command -Name 'magick' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        $oxipngCmd = Get-Command -Name 'oxipng' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        $jpegoptimCmd = Get-Command -Name 'jpegoptim' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        $cwebpCmd = Get-Command -Name 'cwebp' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -eq $magickCmd -and $null -eq $oxipngCmd -and $null -eq $jpegoptimCmd -and $null -eq $cwebpCmd) {
            throw "未找到压缩工具。请安装：winget install ImageMagick.ImageMagick 或 winget install Shssoichiro.Oxipng（jpegoptim / cwebp 可放入软件目录 tools\ 后执行 reload-path）"
        }

        $magickPath = if ($magickCmd) { $magickCmd.Source } else { '' }
        $oxipngPath = if ($oxipngCmd) { $oxipngCmd.Source } else { '' }
        $jpegoptimPath = if ($jpegoptimCmd) { $jpegoptimCmd.Source } else { '' }
        $cwebpPath = if ($cwebpCmd) { $cwebpCmd.Source } else { '' }
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null

        $jobs = foreach ($file in $files) {
            [PSCustomObject]@{
                Src = $file.FullName
                Name = $file.Name
                Ext = $file.Extension.ToLowerInvariant()
                OldBytes = $file.Length
                Dest = Get-TerCmdUniquePath (Join-Path $destRoot $file.Name)
            }
        }

        $results = $jobs | ForEach-Object -Parallel {
            $job = $_
            try {
                if ($job.Ext -eq '.png' -and $using:oxipngPath) {
                    $null = & $using:oxipngPath -o 3 --strip safe --out $job.Dest -- $job.Src 2>&1
                }
                elseif (($job.Ext -eq '.jpg' -or $job.Ext -eq '.jpeg') -and $using:jpegoptimPath) {
                    Copy-Item -LiteralPath $job.Src -Destination $job.Dest -Force -ErrorAction Stop
                    $null = & $using:jpegoptimPath --strip-all --overwrite "--max=$using:Quality" $job.Dest 2>&1
                }
                elseif ($job.Ext -eq '.webp' -and $using:cwebpPath) {
                    $null = & $using:cwebpPath -quiet -q $using:Quality $job.Src -o $job.Dest 2>&1
                }
                elseif ($using:magickPath) {
                    $null = & $using:magickPath $job.Src -strip -quality $using:Quality $job.Dest 2>&1
                }
                else {
                    throw '当前格式缺少对应压缩工具（请安装 ImageMagick，或把 oxipng/jpegoptim/cwebp 放入 tools\）'
                }

                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $job.Dest)) {
                    throw "退出码 $LASTEXITCODE"
                }
                $newBytes = (Get-Item -LiteralPath $job.Dest).Length
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $job.Name; OldBytes = $job.OldBytes; NewBytes = $newBytes; 备注 = [System.IO.Path]::GetFileName($job.Dest) }
            }
            catch {
                [PSCustomObject]@{ 状态 = '失败'; 文件 = $job.Name; OldBytes = $job.OldBytes; NewBytes = 0L; 备注 = $_.Exception.Message }
            }
        } -ThrottleLimit ([Math]::Max(1, $ThrottleLimit))

        $totalOld = 0L; $totalNew = 0L; $okCount = 0; $failCount = 0
        foreach ($r in $results) {
            if ($r.状态 -eq '成功') {
                $totalOld += $r.OldBytes; $totalNew += $r.NewBytes; $okCount++
                $ratio = if ($r.OldBytes -gt 0) { '{0:+0.0;-0.0;0.0}%' -f (($r.NewBytes - $r.OldBytes) * 100.0 / $r.OldBytes) } else { '0%' }
            }
            else {
                $failCount++; $ratio = '-'
            }
            [PSCustomObject]@{
                状态 = $r.状态
                文件 = $r.文件
                原大小 = Format-TerCmdSize $r.OldBytes
                新大小 = if ($r.状态 -eq '成功') { Format-TerCmdSize $r.NewBytes } else { '-' }
                变化 = $ratio
                备注 = $r.备注
            }
        }

        $saved = $totalOld - $totalNew
        Write-Information "完成：成功 $okCount / 失败 $failCount · 共节省 $(Format-TerCmdSize $saved) · 输出目录：$destRoot" -InformationAction Continue
    }
}

function img-watermark {
    <#
    .SYNOPSIS
    批量给图片添加文字水印（基于 ImageMagick，默认输出到 _watermarked；默认只预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Text,
        [Parameter(Position = 1)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateSet('NorthWest', 'North', 'NorthEast', 'West', 'Center', 'East', 'SouthWest', 'South', 'SouthEast')]
        [string]$Position = 'SouthEast',
        [ValidateRange(5, 100)][int]$Opacity = 45,
        [int]$FontSize = 28,
        [string]$Color = 'white',
        [string]$OutDir = '_watermarked',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse -ImagesOnly
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }

        $destRoot = Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_watermarked'
        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 文件 = $file.Name; 水印 = $Text; 位置 = $Position; 目标 = Join-Path $destRoot $file.Name }
            }
            return
        }

        $magick = Require-TerCmdTool -Name 'magick' -InstallHint 'winget install ImageMagick.ImageMagick'
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null

        $alphaHex = '{0:X2}' -f [int][Math]::Round($Opacity * 255 / 100.0)
        $fill = if ($Color -match '^#([0-9A-Fa-f]{6})$') { "#$($Matches[1])$alphaHex" } else { $Color }

        foreach ($file in $files) {
            $dest = Get-TerCmdUniquePath (Join-Path $destRoot $file.Name)
            try {
                $null = & $magick $file.FullName -gravity $Position -pointsize $FontSize -fill $fill -annotate +18+14 $Text $dest 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "magick 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest) }
            }
            catch {
                [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message }
            }
        }
    }
}

function img-strip {
    <#
    .SYNOPSIS
    批量清除图片 EXIF/GPS 等隐私元数据（优先用 exiftool，其次 magick -strip；默认只预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$OutDir = '_stripped',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse -ImagesOnly
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }

        $destRoot = Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_stripped'
        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 文件 = $file.Name; 目标 = Join-Path $destRoot $file.Name }
            }
            return
        }

        $exiftool = Get-Command -Name 'exiftool' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        $magick = Get-Command -Name 'magick' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -eq $exiftool -and $null -eq $magick) {
            throw '未找到元数据工具。请安装：winget install OliverBetz.ExifTool 或 winget install ImageMagick.ImageMagick'
        }

        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = Get-TerCmdUniquePath (Join-Path $destRoot $file.Name)
            try {
                if ($exiftool) {
                    $null = & $exiftool.Source -all= -o $dest -- $file.FullName 2>&1
                }
                else {
                    $null = & $magick.Source $file.FullName -strip $dest 2>&1
                }
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest) }
            }
            catch {
                [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message }
            }
        }
    }
}

# ----------------------------------------------------------------------------
# 文件批处理命令（纯 .NET / PowerShell，无外部依赖）
# ----------------------------------------------------------------------------

function file-rename {
    <#
    .SYNOPSIS
    批量重命名文件：支持前缀/后缀、替换、编号模板 {001}/{name}/{date}、大小写；默认只预览，加 -Apply 执行。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$Prefix,
        [string]$Suffix,
        [string]$Replace,
        [string]$With = '',
        [switch]$Literal,
        [string]$Template,
        [int]$StartIndex = 1,
        [switch]$Lower,
        [switch]$Upper,
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到文件。'; return }

        $index = $StartIndex
        $planned = [System.Collections.Generic.List[object]]::new()
        $usedTargets = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

        foreach ($file in $files) {
            $base = $file.BaseName
            $ext = $file.Extension

            if (-not [string]::IsNullOrEmpty($Template)) {
                $dateStr = $file.LastWriteTime.ToString('yyyyMMdd')
                $newBase = [regex]::Replace($Template, '\{(0+)\}', {
                    param($m)
                    $index.ToString('D' + $m.Groups[1].Value.Length)
                })
                $newBase = $newBase.Replace('{name}', $base).Replace('{date}', $dateStr).Replace('{ext}', $ext.TrimStart('.'))
            }
            else {
                $newBase = $base
                if (-not [string]::IsNullOrEmpty($Replace)) {
                    if ($Literal) {
                        $newBase = $newBase.Replace($Replace, $With)
                    }
                    else {
                        $newBase = [regex]::Replace($newBase, $Replace, $With)
                    }
                }
                if (-not [string]::IsNullOrEmpty($Prefix)) { $newBase = $Prefix + $newBase }
                if (-not [string]::IsNullOrEmpty($Suffix)) { $newBase = $newBase + $Suffix }
            }

            if ($Lower) { $newBase = $newBase.ToLowerInvariant(); $ext = $ext.ToLowerInvariant() }
            elseif ($Upper) { $newBase = $newBase.ToUpperInvariant(); $ext = $ext.ToUpperInvariant() }

            $newName = $newBase + $ext
            $dest = Join-Path $file.DirectoryName $newName
            $index++

            if ($newName -ceq $file.Name) {
                $planned.Add([PSCustomObject]@{ 状态 = '跳过'; 原名称 = $file.Name; 新名称 = $newName; 说明 = '未变化'; Src = $file.FullName; Dest = $dest })
                continue
            }
            if ((Test-Path -LiteralPath $dest) -and ($dest -ine $file.FullName) -or (-not $usedTargets.Add($dest))) {
                $planned.Add([PSCustomObject]@{ 状态 = '冲突'; 原名称 = $file.Name; 新名称 = $newName; 说明 = '目标已存在或重名'; Src = $file.FullName; Dest = $dest })
                continue
            }
            $planned.Add([PSCustomObject]@{ 状态 = '待改'; 原名称 = $file.Name; 新名称 = $newName; 说明 = ''; Src = $file.FullName; Dest = $dest })
        }

        foreach ($item in $planned) {
            if ($item.状态 -ne '待改') {
                [PSCustomObject]@{ 状态 = $item.状态; 原名称 = $item.原名称; 新名称 = $item.新名称; 说明 = $item.说明 }
                continue
            }
            if (-not $Apply -or $WhatIfPreference) {
                [PSCustomObject]@{ 状态 = '预览'; 原名称 = $item.原名称; 新名称 = $item.新名称; 说明 = '未实际修改' }
                continue
            }
            try {
                Rename-Item -LiteralPath $item.Src -NewName $item.新名称 -ErrorAction Stop
                [PSCustomObject]@{ 状态 = '成功'; 原名称 = $item.原名称; 新名称 = $item.新名称; 说明 = '' }
            }
            catch {
                [PSCustomObject]@{ 状态 = '失败'; 原名称 = $item.原名称; 新名称 = $item.新名称; 说明 = $_.Exception.Message }
            }
        }
    }
}

function file-organize {
    <#
    .SYNOPSIS
    按分类 / 扩展名 / 修改日期批量归档文件（默认移动，加 -Copy 复制；默认只预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateSet('category', 'ext', 'year-month', 'date')]
        [string]$By = 'category',
        [string]$OutDir,
        [switch]$Copy,
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到文件。'; return }

        $baseRoot = if ([string]::IsNullOrWhiteSpace($OutDir)) { (Get-Location).ProviderPath } else { Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_organized' }
        $actionName = if ($Copy) { '复制' } else { '移动' }

        foreach ($file in $files) {
            $ext = $file.Extension.ToLowerInvariant()
            $bucket = switch ($By) {
                'ext'        { if ($ext) { $ext.TrimStart('.') } else { '无扩展名' } }
                'year-month' { $file.LastWriteTime.ToString('yyyy\\MM') }
                'date'       { $file.LastWriteTime.ToString('yyyy-MM-dd') }
                default      { if ($script:CategoryMap.ContainsKey($ext)) { $script:CategoryMap[$ext] } else { '其他' } }
            }

            $destDir = Join-Path $baseRoot $bucket
            $destPath = Get-TerCmdUniquePath (Join-Path $destDir $file.Name)

            if (-not $Apply -or $WhatIfPreference) {
                [PSCustomObject]@{ 状态 = "预览($actionName)"; 文件 = $file.Name; 目标目录 = $bucket }
                continue
            }

            try {
                New-Item -ItemType Directory -Force -Path $destDir | Out-Null
                if ($Copy) {
                    Copy-Item -LiteralPath $file.FullName -Destination $destPath -ErrorAction Stop
                }
                else {
                    Move-Item -LiteralPath $file.FullName -Destination $destPath -ErrorAction Stop
                }
                [PSCustomObject]@{ 状态 = "成功($actionName)"; 文件 = $file.Name; 目标目录 = $bucket }
            }
            catch {
                [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 目标目录 = $_.Exception.Message }
            }
        }
    }
}

function file-dedup {
    <#
    .SYNOPSIS
    查找重复文件（先按体积分组再算 SHA256，默认只列出；加 -Quarantine -Apply 移入 _duplicates 隔离区）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [switch]$Recurse,
        [switch]$Quarantine,
        [string]$QuarantineDir = '_duplicates',
        [long]$MinSizeBytes = 1,
        [switch]$Apply
    )
    $files = Resolve-TerCmdItems -InputItems $null -Path $Path -Recurse:$Recurse | Where-Object { $_.Length -ge $MinSizeBytes }
    if ($files.Count -eq 0) { Write-Output '没有找到可检查的文件。'; return }

    $sizeGroups = $files | Group-Object -Property Length | Where-Object { $_.Count -gt 1 }
    if (-not $sizeGroups) {
        Write-Output '未发现重复文件。'
        return
    }

    $hashMap = @{}
    foreach ($group in $sizeGroups) {
        foreach ($file in $group.Group) {
            try {
                $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256 -ErrorAction Stop).Hash
                if (-not $hashMap.ContainsKey($hash)) {
                    $hashMap[$hash] = [System.Collections.Generic.List[System.IO.FileInfo]]::new()
                }
                $hashMap[$hash].Add($file)
            }
            catch { }
        }
    }

    $dupGroups = $hashMap.GetEnumerator() | Where-Object { $_.Value.Count -gt 1 }
    if (-not $dupGroups) {
        Write-Output '未发现重复文件。'
        return
    }

    $destRoot = if ($Quarantine) { Resolve-TerCmdOutDir -OutDir $QuarantineDir -DefaultName '_duplicates' } else { '' }
    $groupId = 0
    $wasted = 0L

    foreach ($entry in $dupGroups) {
        $groupId++
        $ordered = $entry.Value | Sort-Object LastWriteTime
        $keeper = $ordered[0]
        foreach ($dup in ($ordered | Select-Object -Skip 1)) {
            $wasted += $dup.Length
            $status = '重复'
            if ($Quarantine) {
                if (-not $Apply -or $WhatIfPreference) {
                    $status = '预览隔离'
                }
                else {
                    try {
                        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
                        $target = Get-TerCmdUniquePath (Join-Path $destRoot $dup.Name)
                        Move-Item -LiteralPath $dup.FullName -Destination $target -ErrorAction Stop
                        $status = '已隔离'
                    }
                    catch {
                        $status = '失败: ' + $_.Exception.Message
                    }
                }
            }
            [PSCustomObject]@{
                组 = $groupId
                状态 = $status
                大小 = Format-TerCmdSize $dup.Length
                重复文件 = $dup.FullName
                保留 = $keeper.Name
            }
        }
    }

    Write-Information "共发现 $groupId 组重复文件，冗余体积 $(Format-TerCmdSize $wasted)（默认不删除；加 -Quarantine 移至 _duplicates）" -InformationAction Continue
}

function file-pack {
    <#
    .SYNOPSIS
    批量打包文件或子目录（zip / 7z；支持 -Password 加密、-VolumeSize 分卷；-ByFolder 按子目录分别打包；默认只预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [ValidateSet('zip', '7z')][string]$Format = 'zip',
        [string]$OutFile,
        [string]$OutDir = '_archives',
        [string]$Password,
        [string]$VolumeSize,
        [switch]$ByFolder,
        [switch]$Apply
    )
    $root = if ([string]::IsNullOrWhiteSpace($Path)) { (Get-Location).ProviderPath } else { (Resolve-Path -LiteralPath $Path -ErrorAction Stop).ProviderPath }
    $destRoot = Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_archives'
    $preview = (-not $Apply) -or $WhatIfPreference
    if ($ByFolder -and ($Password -or $VolumeSize)) {
        throw '-ByFolder 暂不支持与 -Password / -VolumeSize 同时使用。'
    }

    $use7z = ($Format -eq '7z') -or $Password -or $VolumeSize
    $7zPath = if ($use7z -and -not $preview) { Require-TerCmdTool -Name '7z' -InstallHint 'winget install 7zip.7zip' } else { '' }

    if ($ByFolder) {
        $folders = Get-ChildItem -LiteralPath $root -Directory | Where-Object { $_.Name -ne [System.IO.Path]::GetFileName($destRoot) }
        if (-not $folders) { Write-Output '没有可打包的子目录。'; return }
        if (-not $preview) { New-Item -ItemType Directory -Force -Path $destRoot | Out-Null }

        foreach ($folder in $folders) {
            $archive = Get-TerCmdUniquePath (Join-Path $destRoot "$($folder.Name).$Format")
            if ($preview) {
                [PSCustomObject]@{ 状态 = '预览'; 来源 = $folder.Name; 归档 = $archive }
                continue
            }
            try {
                if ($Format -eq 'zip') {
                    Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
                    [System.IO.Compression.ZipFile]::CreateFromDirectory($folder.FullName, $archive)
                }
                else {
                    $null = & $7zPath a -y $archive "$($folder.FullName)\*" 2>&1
                    if ($LASTEXITCODE -ne 0) { throw "7z 退出码 $LASTEXITCODE" }
                }
                $size = (Get-Item -LiteralPath $archive).Length
                [PSCustomObject]@{ 状态 = '成功'; 来源 = $folder.Name; 大小 = Format-TerCmdSize $size; 归档 = [System.IO.Path]::GetFileName($archive) }
            }
            catch {
                [PSCustomObject]@{ 状态 = '失败'; 来源 = $folder.Name; 大小 = '-'; 归档 = $_.Exception.Message }
            }
        }
        return
    }

    $name = if ([string]::IsNullOrWhiteSpace($OutFile)) {
        (Split-Path -Leaf $root) + '.' + $Format
    }
    else {
        $OutFile
    }
    $archivePath = if ([System.IO.Path]::IsPathRooted($name)) { $name } else { Join-Path $destRoot $name }
    if ($preview) {
        [PSCustomObject]@{ 状态 = '预览'; 来源 = $root; 归档 = $archivePath }
        return
    }

    New-Item -ItemType Directory -Force -Path ([System.IO.Path]::GetDirectoryName($archivePath)) | Out-Null
    $archivePath = Get-TerCmdUniquePath $archivePath
    if ($Password -or $VolumeSize) {
        $sevenArgs = @('a', '-y')
        if ($Format -eq 'zip') { $sevenArgs += '-tzip' }
        if ($Password) { $sevenArgs += "-p$Password" }
        if ($VolumeSize) { $sevenArgs += "-v$VolumeSize" }
        $sevenArgs += @($archivePath, "$root\*")
        $null = & $7zPath @sevenArgs 2>&1
        if ($LASTEXITCODE -ne 0) { throw "7z 退出码 $LASTEXITCODE" }
        $partFiles = @(Get-ChildItem -LiteralPath ([System.IO.Path]::GetDirectoryName($archivePath)) -Filter ([System.IO.Path]::GetFileName($archivePath) + '.*') -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '\.\d{3}$' })
        if (-not (Test-Path -LiteralPath $archivePath) -and $partFiles.Count -gt 0) {
            $totalBytes = ($partFiles | Measure-Object -Property Length -Sum).Sum
            $firstPart = ($partFiles | Sort-Object Name | Select-Object -First 1).Name
            [PSCustomObject]@{ 状态 = '成功'; 来源 = $root; 大小 = Format-TerCmdSize $totalBytes; 归档 = (Join-Path ([System.IO.Path]::GetDirectoryName($archivePath)) $firstPart) + ' 起'; 加密 = if ($Password) { '有' } else { '' }; 分卷 = "$($partFiles.Count) 个" }
            return
        }
        $size = (Get-Item -LiteralPath $archivePath).Length
        [PSCustomObject]@{ 状态 = '成功'; 来源 = $root; 大小 = Format-TerCmdSize $size; 归档 = $archivePath; 加密 = if ($Password) { '有' } else { '' }; 分卷 = $VolumeSize }
        return
    }
    if ($Format -eq 'zip') {
        Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
        [System.IO.Compression.ZipFile]::CreateFromDirectory($root, $archivePath)
    }
    else {
        $null = & $7zPath a -y $archivePath "$root\*" 2>&1
        if ($LASTEXITCODE -ne 0) { throw "7z 退出码 $LASTEXITCODE" }
    }
    $size = (Get-Item -LiteralPath $archivePath).Length
    [PSCustomObject]@{ 状态 = '成功'; 来源 = $root; 大小 = Format-TerCmdSize $size; 归档 = $archivePath }
}

function img-crop {
    <#
    .SYNOPSIS
    批量裁剪图片（ImageMagick；-Geometry 如 800x600+100+50 或 800x600；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [Parameter(Mandatory)][string]$Geometry,
        [string]$OutDir = '_cropped',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse -ImagesOnly
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }
        $destRoot = Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_cropped'
        # ImageMagick tiles the image when the geometry has no offset ("WxH"); add +0+0 so it is a single crop.
        $cropGeometry = $Geometry.Trim()
        if ($cropGeometry -notmatch '[+-]') { $cropGeometry = "$cropGeometry+0+0" }
        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 裁剪区域 = $cropGeometry; 目标 = (Join-Path $destRoot $file.Name) }
            }
            return
        }
        $magick = Require-TerCmdTool -Name 'magick' -InstallHint 'winget install ImageMagick.ImageMagick'
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = Get-TerCmdUniquePath (Join-Path $destRoot $file.Name)
            try {
                $null = & $magick $file.FullName -crop $cropGeometry +repage $dest 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "magick 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest) }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message } }
        }
    }
}

function img-rotate {
    <#
    .SYNOPSIS
    批量旋转图片（ImageMagick -Angle，如 90/180/270 或任意角度；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [Parameter(Mandatory)][double]$Angle,
        [string]$OutDir = '_rotated',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse -ImagesOnly
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }
        $destRoot = Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_rotated'
        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 角度 = $Angle; 目标 = (Join-Path $destRoot $file.Name) }
            }
            return
        }
        $magick = Require-TerCmdTool -Name 'magick' -InstallHint 'winget install ImageMagick.ImageMagick'
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = Get-TerCmdUniquePath (Join-Path $destRoot $file.Name)
            try {
                $null = & $magick $file.FullName -rotate $Angle $dest 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "magick 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest) }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message } }
        }
    }
}

function img-join {
    <#
    .SYNOPSIS
    拼接多张图片（-Direction horizontal|vertical，按输入顺序；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateSet('horizontal', 'vertical')][string]$Direction = 'vertical',
        [string]$OutFile,
        [string]$OutDir = '_joined',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse -ImagesOnly
        if ($files.Count -lt 2) { Write-Output '至少需要两张图片（按管道顺序拼接）。'; return }
        $destRoot = Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_joined'
        $name = if ([string]::IsNullOrWhiteSpace($OutFile)) { 'joined_' + (Get-Date -Format 'yyyyMMdd_HHmmss') + '.png' } else { $OutFile }
        $dest = if ([System.IO.Path]::IsPathRooted($name)) { $name } else { Join-Path $destRoot $name }
        if (-not $Apply -or $WhatIfPreference) {
            [PSCustomObject]@{ 状态 = '预览'; 方向 = $Direction; 数量 = $files.Count; 输出 = $dest; 输入 = (($files | ForEach-Object Name) -join ', ') }
            return
        }
        $magick = Require-TerCmdTool -Name 'magick' -InstallHint 'winget install ImageMagick.ImageMagick'
        New-Item -ItemType Directory -Force -Path ([System.IO.Path]::GetDirectoryName($dest)) | Out-Null
        $dest = Get-TerCmdUniquePath $dest
        $op = if ($Direction -eq 'horizontal') { '+append' } else { '-append' }
        try {
            $null = & $magick @($files | ForEach-Object FullName) $op $dest 2>&1
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "magick 退出码 $LASTEXITCODE" }
            [PSCustomObject]@{ 状态 = '成功'; 输出 = $dest; 数量 = $files.Count }
        }
        catch { [PSCustomObject]@{ 状态 = '失败'; 输出 = $_.Exception.Message; 数量 = $files.Count } }
    }
}

function img-removebg {
    <#
    .SYNOPSIS
    按背景色去背景（ImageMagick -fuzz -transparent，输出透明 PNG；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$Color = 'white',
        [ValidateRange(0, 100)][double]$Fuzz = 10,
        [string]$OutDir = '_removedbg',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse -ImagesOnly
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }
        $destRoot = Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_removedbg'
        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 背景色 = $Color; 容差 = "$Fuzz%"; 目标 = (Join-Path $destRoot ($file.BaseName + '.png')) }
            }
            return
        }
        $magick = Require-TerCmdTool -Name 'magick' -InstallHint 'winget install ImageMagick.ImageMagick'
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = Get-TerCmdUniquePath (Join-Path $destRoot ($file.BaseName + '.png'))
            try {
                $null = & $magick $file.FullName -fuzz "$Fuzz%" -transparent $Color $dest 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "magick 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest) }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message } }
        }
    }
}

function file-unpack {
    <#
    .SYNOPSIS
    解压归档（zip/7z/rar/tar 等；有 7z 用 7z，仅 .zip 时可用内置 Expand-Archive；默认预览，加 -Apply 解压）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$OutDir,
        [string]$Password,
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $archiveExts = @('.zip', '.7z', '.rar', '.tar', '.gz', '.tgz', '.bz2', '.xz', '.001')
        $files = @(Resolve-TerCmdItems -InputItems $collected.ToArray() -Path $Path -Recurse:$Recurse | Where-Object { $archiveExts -contains $_.Extension.ToLowerInvariant() })
        if ($files.Count -eq 0) { Write-Output '没有找到可解压的归档文件。'; return }
        $destRoot = if ([string]::IsNullOrWhiteSpace($OutDir)) { (Get-Location).ProviderPath } else { Resolve-TerCmdOutDir -OutDir $OutDir -DefaultName '_unpacked' }

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 归档 = $file.Name; 目标目录 = (Join-Path $destRoot $file.BaseName); 加密 = if ($Password) { '有' } else { '' } }
            }
            return
        }

        $sevenZip = Get-Command -Name '7z' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        $sevenPath = if ($sevenZip) { $sevenZip.Source } else { '' }
        foreach ($file in $files) {
            $targetDir = Get-TerCmdUniquePath (Join-Path $destRoot $file.BaseName)
            try {
                New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
                if ($sevenPath) {
                    $sevenArgs = @('x', '-y', "-o$targetDir")
                    if ($Password) { $sevenArgs += "-p$Password" }
                    $sevenArgs += $file.FullName
                    $null = & $sevenPath @sevenArgs 2>&1
                    if ($LASTEXITCODE -ne 0) { throw "7z 退出码 $LASTEXITCODE" }
                }
                elseif ($file.Extension.ToLowerInvariant() -eq '.zip' -and -not $Password) {
                    Expand-Archive -LiteralPath $file.FullName -DestinationPath $targetDir -Force -ErrorAction Stop
                }
                elseif ($Password) {
                    throw "加密归档需要 7z。请安装：winget install 7zip.7zip（或把 7z.exe/7za.exe 放入 tools\ 后执行 reload-path）"
                }
                else {
                    throw "未找到 7z。请安装：winget install 7zip.7zip（或把 7z.exe/7za.exe 放入 tools\ 后执行 reload-path）"
                }
                $count = @(Get-ChildItem -LiteralPath $targetDir -Recurse -File -ErrorAction SilentlyContinue).Count
                [PSCustomObject]@{ 状态 = '成功'; 归档 = $file.Name; 文件数 = $count; 目标目录 = $targetDir }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 归档 = $file.Name; 文件数 = '-'; 目标目录 = $_.Exception.Message } }
        }
    }
}

Export-ModuleMember -Function @(
    'img-info'
    'img-resize'
    'img-convert'
    'img-compress'
    'img-watermark'
    'img-strip'
    'img-crop'
    'img-rotate'
    'img-join'
    'img-removebg'
    'file-rename'
    'file-organize'
    'file-dedup'
    'file-pack'
    'file-unpack'
)
