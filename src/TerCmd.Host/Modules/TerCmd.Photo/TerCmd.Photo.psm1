# TerCmd.Photo - 内置照片整理与 EXIF 工具（ExifTool）
# 约定：会改文件的命令默认只输出预览表格，加 -Apply 才执行；不覆盖原文件。

Set-StrictMode -Version Latest

$script:PhotoExtensions = @('.jpg', '.jpeg', '.png', '.webp', '.gif', '.bmp', '.tif', '.tiff', '.heic', '.heif', '.avif', '.jfif')
$script:ExifHint = 'winget install OliverBetz.ExifTool'

function script:Get-Prop {
    param($Object, [string]$Name)
    if ($null -eq $Object) { return $null }
    $p = $Object.PSObject.Properties[$Name]
    if ($null -eq $p) { return $null }
    return $p.Value
}

function script:Get-ExifDate {
    param($Object)
    foreach ($name in @('DateTimeOriginal', 'CreateDate', 'ModifyDate')) {
        $raw = Get-Prop $Object $name
        if ($raw) {
            $text = [string]$raw
            $formats = @('yyyy:MM:dd HH:mm:ss', 'yyyy:MM:dd HH:mm:ssK', 'yyyy-MM-dd HH:mm:ss', 'yyyy-MM-ddTHH:mm:ss')
            foreach ($fmt in $formats) {
                $dt = [datetime]::MinValue
                if ([datetime]::TryParseExact($text, $fmt, [System.Globalization.CultureInfo]::InvariantCulture,
                        [System.Globalization.DateTimeStyles]::AssumeLocal, [ref]$dt)) {
                    return $dt
                }
            }
            $dt = [datetime]::MinValue
            if ([datetime]::TryParse($text, [ref]$dt)) { return $dt }
        }
    }
    return $null
}

function script:Get-PhotoInfo {
    param([string]$ExifTool, [System.IO.FileInfo[]]$Files)
    if ($Files.Count -eq 0) { return @() }
    $paths = @($Files | ForEach-Object { $_.FullName })
    $raw = & $ExifTool -j -n -DateTimeOriginal -CreateDate -ModifyDate -Make -Model -ImageWidth -ImageHeight -GPSLatitude -GPSLongitude -- @paths 2>$null
    if ($LASTEXITCODE -ne 0) { throw "exiftool 退出码 $LASTEXITCODE" }
    $items = @(($raw -join "`n") | ConvertFrom-Json)
    $result = [System.Collections.Generic.List[object]]::new()
    foreach ($item in $items) {
        $source = [string](Get-Prop $item 'SourceFile')
        $file = $Files | Where-Object { $_.FullName -ieq $source } | Select-Object -First 1
        if ($null -eq $file) { $file = $Files | Where-Object { $_.Name -ieq [System.IO.Path]::GetFileName($source) } | Select-Object -First 1 }
        $result.Add([PSCustomObject]@{ File = $file; Exif = $item })
    }
    return $result.ToArray()
}

function photo-info {
    <#
    .SYNOPSIS
    读取照片 EXIF 信息（拍摄时间、相机、尺寸、GPS；需要 exiftool）。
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
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:PhotoExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }
        $exiftool = __tc-tool -Name 'exiftool' -Hint $script:ExifHint
        try {
            $rows = Get-PhotoInfo -ExifTool $exiftool -Files $files
            foreach ($row in $rows) {
                $exif = $row.Exif
                $dt = Get-ExifDate $exif
                if ($null -eq $dt -and $row.File) { $dt = $row.File.LastWriteTime }
                $make = [string](Get-Prop $exif 'Make')
                $model = [string](Get-Prop $exif 'Model')
                $camera = ($make + ' ' + $model).Trim()
                if (-not $camera) { $camera = '-' }
                $w = Get-Prop $exif 'ImageWidth'
                $h = Get-Prop $exif 'ImageHeight'
                $size = if ($w -and $h) { "${w}x${h}" } else { '-' }
                $lat = Get-Prop $exif 'GPSLatitude'
                $lon = Get-Prop $exif 'GPSLongitude'
                $gps = if ($null -ne $lat -and $null -ne $lon) { "$lat, $lon" } else { '-' }
                [PSCustomObject]@{
                    名称     = if ($row.File) { $row.File.Name } else { [string](Get-Prop $exif 'SourceFile') }
                    拍摄时间 = if ($null -ne $dt) { $dt.ToString('yyyy-MM-dd HH:mm:ss') } else { '-' }
                    相机     = $camera
                    尺寸     = $size
                    GPS      = $gps
                    路径     = if ($row.File) { $row.File.FullName } else { [string](Get-Prop $exif 'SourceFile') }
                }
            }
        }
        catch { Write-Error $_.Exception.Message }
    }
}

function photo-rename {
    <#
    .SYNOPSIS
    按拍摄时间批量重命名照片（模板默认 {date}_{001}；令牌 {date}/{time}/{001}/{name}；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$Template = '{date}_{001}',
        [int]$StartIndex = 1,
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:PhotoExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }
        $exiftool = __tc-tool -Name 'exiftool' -Hint $script:ExifHint
        $info = $null
        try { $info = Get-PhotoInfo -ExifTool $exiftool -Files $files } catch { Write-Error $_.Exception.Message; return }
        $index = $StartIndex
        foreach ($row in $info) {
            $file = $row.File
            if ($null -eq $file) { continue }
            $dt = Get-ExifDate $row.Exif
            if ($null -eq $dt) { $dt = $file.LastWriteTime }
            $name = $Template.Replace('{date}', $dt.ToString('yyyyMMdd')).Replace('{time}', $dt.ToString('HHmmss')).Replace('{001}', $index.ToString('000')).Replace('{name}', $file.BaseName)
            $newName = "$name$($file.Extension)"
            $newPath = Join-Path $file.DirectoryName $newName
            $status = if ($newName -eq $file.Name) { '不变' } elseif (Test-Path -LiteralPath $newPath) { '冲突' } else { '待改' }
            $rowOut = [PSCustomObject]@{
                状态     = if ($status -eq '待改' -and (-not $Apply -or $WhatIfPreference)) { '预览' } else { $status }
                原名称   = $file.Name
                新名称   = $newName
                拍摄时间 = $dt.ToString('yyyy-MM-dd HH:mm:ss')
                说明     = if ($status -eq '冲突') { '目标已存在' } elseif ($status -eq '不变') { '无需修改' } elseif (-not $Apply -or $WhatIfPreference) { '未实际修改' } else { '' }
            }
            if ($status -eq '待改' -and $Apply -and -not $WhatIfPreference) {
                try {
                    Rename-Item -LiteralPath $file.FullName -NewName $newName -ErrorAction Stop
                    $rowOut.状态 = '成功'
                }
                catch {
                    $rowOut.状态 = '失败'
                    $rowOut.说明 = $_.Exception.Message
                }
            }
            $rowOut
            $index++
        }
    }
}

function photo-organize {
    <#
    .SYNOPSIS
    按拍摄时间归档照片（-By year|year-month|date，默认移动，-Copy 复制；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateSet('year', 'year-month', 'date')][string]$By = 'year-month',
        [string]$OutDir,
        [switch]$Copy,
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:PhotoExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }
        $exiftool = __tc-tool -Name 'exiftool' -Hint $script:ExifHint
        $info = $null
        try { $info = Get-PhotoInfo -ExifTool $exiftool -Files $files } catch { Write-Error $_.Exception.Message; return }
        $baseRoot = if ([string]::IsNullOrWhiteSpace($OutDir)) { (Get-Location).ProviderPath } else { __tc-outdir -OutDir $OutDir -DefaultName '_photos' }
        $actionName = if ($Copy) { '复制' } else { '移动' }

        foreach ($row in $info) {
            $file = $row.File
            if ($null -eq $file) { continue }
            $dt = Get-ExifDate $row.Exif
            if ($null -eq $dt) { $dt = $file.LastWriteTime }
            $bucket = switch ($By) {
                'year'       { $dt.ToString('yyyy') }
                'date'       { $dt.ToString('yyyy-MM-dd') }
                default      { $dt.ToString('yyyy\\MM') }
            }
            $destDir = Join-Path $baseRoot $bucket
            $destPath = __tc-unique (Join-Path $destDir $file.Name)

            if (-not $Apply -or $WhatIfPreference) {
                [PSCustomObject]@{ 状态 = "预览($actionName)"; 文件 = $file.Name; 拍摄时间 = $dt.ToString('yyyy-MM-dd HH:mm:ss'); 目标目录 = $bucket }
                continue
            }

            try {
                New-Item -ItemType Directory -Force -Path $destDir | Out-Null
                if ($Copy) { Copy-Item -LiteralPath $file.FullName -Destination $destPath -ErrorAction Stop }
                else { Move-Item -LiteralPath $file.FullName -Destination $destPath -ErrorAction Stop }
                [PSCustomObject]@{ 状态 = "成功($actionName)"; 文件 = $file.Name; 拍摄时间 = $dt.ToString('yyyy-MM-dd HH:mm:ss'); 目标目录 = $bucket }
            }
            catch {
                [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 拍摄时间 = $dt.ToString('yyyy-MM-dd HH:mm:ss'); 目标目录 = $_.Exception.Message }
            }
        }
    }
}

function exif-set {
    <#
    .SYNOPSIS
    写入 EXIF 标签（输出副本到 _exif 目录，不改原文件；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][ValidateSet('DateTimeOriginal', 'CreateDate', 'ModifyDate', 'Artist', 'Copyright', 'Comment', 'UserComment', 'Make', 'Model', 'GPSLatitude', 'GPSLongitude', 'GPSPosition')][string]$Tag,
        [Parameter(Mandatory, Position = 1)][string]$Value,
        [Parameter(Position = 2)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$OutDir = '_exif',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:PhotoExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到图片文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_exif'

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 标签 = $Tag; 值 = $Value; 目标副本 = (Join-Path $destRoot $file.Name) }
            }
            return
        }

        $exiftool = __tc-tool -Name 'exiftool' -Hint $script:ExifHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $copy = __tc-unique (Join-Path $destRoot $file.Name)
            try {
                Copy-Item -LiteralPath $file.FullName -Destination $copy -ErrorAction Stop
                $null = & $exiftool -overwrite_original "-$Tag=$Value" $copy 2>&1
                if ($LASTEXITCODE -ne 0) { throw "exiftool 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 标签 = $Tag; 值 = $Value; 目标副本 = $copy }
            }
            catch {
                [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 标签 = $Tag; 值 = $Value; 目标副本 = $_.Exception.Message }
            }
        }
    }
}

Export-ModuleMember -Function @('photo-info', 'photo-rename', 'photo-organize', 'exif-set')
