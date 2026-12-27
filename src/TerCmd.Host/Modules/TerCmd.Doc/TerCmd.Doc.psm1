# TerCmd.Doc - 内置文档与 PDF 批处理（Pandoc / pdfcpu / qpdf / Poppler）
# 约定：会改文件的命令默认只输出预览表格，加 -Apply 才执行；输出写到新目录，不覆盖原文件。

Set-StrictMode -Version Latest

$script:DocExtensions = @('.md', '.markdown', '.docx', '.doc', '.html', '.htm', '.epub', '.rtf', '.odt', '.txt', '.tex', '.rst', '.org', '.ipynb')
$script:PandocHint = 'winget install JohnMacFarlane.Pandoc'
$script:PdfCpuHint = 'winget install PDFcpu.PDFcpu'
$script:QpdfHint = '下载 qpdf 便携版放入软件目录 tools\（或 winget install qpdf.qpdf）'
$script:PopplerHint = '下载 Poppler for Windows 便携版（pdfinfo/pdftotext/pdftoppm）放入软件目录 tools\'

function doc-convert {
    <#
    .SYNOPSIS
    文档格式互转（Pandoc：Markdown/Word/HTML/EPUB/RTF/ODT/TXT/PDF；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][ValidateSet('md', 'docx', 'html', 'epub', 'rtf', 'odt', 'txt', 'pdf')][string]$To,
        [Parameter(Position = 1)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$OutDir = '_converted',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions $script:DocExtensions -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到文档文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_converted'
        $note = if ($To -eq 'pdf') { 'PDF 输出需要 Pandoc 配合 LaTeX 引擎（pdflatex/xelatex 等）' } else { '' }

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 目标 = (Join-Path $destRoot ($file.BaseName + '.' + $To)); 参数 = if ($note) { $note } else { "$($file.Extension) -> .$To" } }
            }
            return
        }

        $pandoc = __tc-tool -Name 'pandoc' -Hint $script:PandocHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = __tc-unique (Join-Path $destRoot ($file.BaseName + '.' + $To))
            try {
                $null = & $pandoc $file.FullName -o $dest 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "pandoc 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest); 大小 = __tc-size (Get-Item -LiteralPath $dest).Length }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message; 大小 = '' } }
        }
    }
}

function pdf-info {
    <#
    .SYNOPSIS
    读取 PDF 信息（页数/版本/页面大小/标题/大小；优先 pdfinfo，其次 qpdf）。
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
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions @('.pdf') -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到 PDF 文件。'; return }
        $pdfinfo = if (__tc-has 'pdfinfo') { __tc-tool -Name 'pdfinfo' -Hint $script:PopplerHint } else { $null }
        $qpdf = if (-not $pdfinfo -and (__tc-has 'qpdf')) { __tc-tool -Name 'qpdf' -Hint $script:QpdfHint } else { $null }
        if (-not $pdfinfo -and -not $qpdf) {
            throw "未找到 PDF 信息工具。推荐安装：$($script:PopplerHint)；或 $($script:QpdfHint)。"
        }
        foreach ($file in $files) {
            try {
                if ($pdfinfo) {
                    $out = & $pdfinfo $file.FullName 2>$null
                    if ($LASTEXITCODE -ne 0) { throw "pdfinfo 退出码 $LASTEXITCODE" }
                    $map = @{}
                    foreach ($line in $out) {
                        $idx = $line.IndexOf(':')
                        if ($idx -gt 0) { $map[$line.Substring(0, $idx).Trim()] = $line.Substring($idx + 1).Trim() }
                    }
                    [PSCustomObject]@{
                        名称     = $file.Name
                        页数     = if ($map.ContainsKey('Pages')) { $map['Pages'] } else { '-' }
                        版本     = if ($map.ContainsKey('PDF version')) { $map['PDF version'] } else { '-' }
                        页面大小 = if ($map.ContainsKey('Page size')) { $map['Page size'] } else { '-' }
                        标题     = if ($map.ContainsKey('Title')) { $map['Title'] } else { '-' }
                        加密     = if ($map.ContainsKey('Encrypted')) { $map['Encrypted'] } else { '-' }
                        大小     = __tc-size $file.Length
                    }
                }
                else {
                    $pageOut = & $qpdf --show-npages $file.FullName 2>$null
                    if ($LASTEXITCODE -ne 0) { throw "qpdf 退出码 $LASTEXITCODE" }
                    $firstPageLine = @($pageOut | Select-Object -First 1)
                    $pages = if ($firstPageLine.Count -gt 0) { [string]$firstPageLine[0] } else { '-' }
                    [PSCustomObject]@{ 名称 = $file.Name; 页数 = $pages; 版本 = '-'; 页面大小 = '-'; 标题 = '-'; 加密 = '-'; 大小 = __tc-size $file.Length }
                }
            }
            catch { [PSCustomObject]@{ 名称 = $file.Name; 页数 = '-'; 版本 = '-'; 页面大小 = '-'; 标题 = '-'; 加密 = '-'; 大小 = __tc-size $file.Length; 错误 = $_.Exception.Message } }
        }
    }
}

function pdf-merge {
    <#
    .SYNOPSIS
    合并多个 PDF 为一个文件（优先 pdfcpu，其次 qpdf；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$OutFile = 'merged.pdf',
        [string]$OutDir = '_pdf',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions @('.pdf') -Recurse:$Recurse
        if ($files.Count -lt 2) { Write-Output '至少需要两个 PDF 文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_pdf'
        $dest = if ([System.IO.Path]::IsPathRooted($OutFile)) { $OutFile } else { Join-Path $destRoot $OutFile }

        if (-not $Apply -or $WhatIfPreference) {
            [PSCustomObject]@{ 状态 = '预览'; 数量 = $files.Count; 输出 = $dest; 输入 = (($files | ForEach-Object Name) -join ', ') }
            return
        }

        $pdfcpu = if (__tc-has 'pdfcpu') { __tc-tool -Name 'pdfcpu' -Hint $script:PdfCpuHint } else { $null }
        $qpdf = if (-not $pdfcpu -and (__tc-has 'qpdf')) { __tc-tool -Name 'qpdf' -Hint $script:QpdfHint } else { $null }
        if (-not $pdfcpu -and -not $qpdf) {
            throw "未找到 PDF 合并工具。推荐安装：$($script:PdfCpuHint)；或 $($script:QpdfHint)。"
        }
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        $dest = __tc-unique $dest
        try {
            if ($pdfcpu) {
                $null = & $pdfcpu merge -q $dest @($files | ForEach-Object FullName) 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "pdfcpu 退出码 $LASTEXITCODE" }
            }
            else {
                $args = @('--empty', '--pages') + @($files | ForEach-Object FullName) + @('--', $dest)
                $null = & $qpdf @args 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "qpdf 退出码 $LASTEXITCODE" }
            }
            [PSCustomObject]@{ 状态 = '成功'; 输出 = $dest; 数量 = $files.Count; 大小 = __tc-size (Get-Item -LiteralPath $dest).Length }
        }
        catch { [PSCustomObject]@{ 状态 = '失败'; 输出 = $_.Exception.Message; 数量 = $files.Count; 大小 = '' } }
    }
}

function pdf-split {
    <#
    .SYNOPSIS
    拆分 PDF（默认每页一个文件；-Span N 每 N 页一个；优先 pdfcpu，其次 qpdf；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [int]$Span = 0,
        [string]$OutDir = '_split',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions @('.pdf') -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到 PDF 文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_split'
        $mode = if ($Span -gt 0) { "每 $Span 页" } else { '每页一个文件' }

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 文件 = $file.Name; 方式 = $mode; 目标目录 = (Join-Path $destRoot $file.BaseName) }
            }
            return
        }

        $pdfcpu = if (__tc-has 'pdfcpu') { __tc-tool -Name 'pdfcpu' -Hint $script:PdfCpuHint } else { $null }
        $qpdf = if (-not $pdfcpu -and (__tc-has 'qpdf')) { __tc-tool -Name 'qpdf' -Hint $script:QpdfHint } else { $null }
        if (-not $pdfcpu -and -not $qpdf) {
            throw "未找到 PDF 拆分工具。推荐安装：$($script:PdfCpuHint)；或 $($script:QpdfHint)。"
        }
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $targetDir = __tc-unique (Join-Path $destRoot $file.BaseName)
            try {
                New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
                if ($pdfcpu) {
                    $args = @('split', '-q', $file.FullName, $targetDir)
                    if ($Span -gt 0) { $args += "$Span" }
                    $null = & $pdfcpu @args 2>&1
                    if ($LASTEXITCODE -ne 0) { throw "pdfcpu 退出码 $LASTEXITCODE" }
                }
                else {
                    $pageOut = & $qpdf --show-npages $file.FullName 2>$null
                    if ($LASTEXITCODE -ne 0) { throw "qpdf 退出码 $LASTEXITCODE" }
                    $firstPageLine = @($pageOut | Select-Object -First 1)
                    $pages = if ($firstPageLine.Count -gt 0) { [int][string]$firstPageLine[0] } else { 0 }
                    if ($pages -le 0) { throw "qpdf 读取页数失败" }
                    $step = if ($Span -gt 0) { $Span } else { 1 }
                    for ($p = 1; $p -le $pages; $p += $step) {
                        $last = [Math]::Min($p + $step - 1, $pages)
                        $dest = Join-Path $targetDir ("{0}_{1}-{2}.pdf" -f $file.BaseName, $p, $last)
                        $null = & $qpdf $file.FullName --pages '.' "$p-$last" -- $dest 2>&1
                        if ($LASTEXITCODE -ne 0) { throw "qpdf 退出码 $LASTEXITCODE" }
                    }
                }
                $count = @(Get-ChildItem -LiteralPath $targetDir -Filter *.pdf -File -ErrorAction SilentlyContinue).Count
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 方式 = $mode; 输出 = "$count 个文件"; 目录 = $targetDir }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 方式 = $mode; 输出 = $_.Exception.Message; 目录 = $targetDir } }
        }
    }
}

function pdf-encrypt {
    <#
    .SYNOPSIS
    加密 PDF（AES-256；优先 pdfcpu，其次 qpdf；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Password,
        [Parameter(Position = 1)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$OwnerPassword,
        [string]$OutDir = '_pdf',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions @('.pdf') -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到 PDF 文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_pdf'

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 目标 = (Join-Path $destRoot ("{0}_encrypted.pdf" -f $file.BaseName)); 加密 = 'AES-256' }
            }
            return
        }

        $pdfcpu = if (__tc-has 'pdfcpu') { __tc-tool -Name 'pdfcpu' -Hint $script:PdfCpuHint } else { $null }
        $qpdf = if (-not $pdfcpu -and (__tc-has 'qpdf')) { __tc-tool -Name 'qpdf' -Hint $script:QpdfHint } else { $null }
        if (-not $pdfcpu -and -not $qpdf) {
            throw "未找到 PDF 加密工具。推荐安装：$($script:PdfCpuHint)；或 $($script:QpdfHint)。"
        }
        $owner = if ([string]::IsNullOrWhiteSpace($OwnerPassword)) { $Password } else { $OwnerPassword }
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = __tc-unique (Join-Path $destRoot ("{0}_encrypted.pdf" -f $file.BaseName))
            try {
                if ($pdfcpu) {
                    $null = & $pdfcpu encrypt --upw $Password --opw $owner -q $file.FullName $dest 2>&1
                    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "pdfcpu 退出码 $LASTEXITCODE" }
                }
                else {
                    $null = & $qpdf --encrypt $Password $owner 256 -- $file.FullName $dest 2>&1
                    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "qpdf 退出码 $LASTEXITCODE" }
                }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest) }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message } }
        }
    }
}

function pdf-compress {
    <#
    .SYNOPSIS
    压缩 PDF 体积（优先 pdfcpu optimize，其次 qpdf；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$OutDir = '_compressed',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions @('.pdf') -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到 PDF 文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_compressed'

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 原文件 = $file.Name; 原大小 = __tc-size $file.Length; 目标 = (Join-Path $destRoot ("{0}_optimized.pdf" -f $file.BaseName)) }
            }
            return
        }

        $pdfcpu = if (__tc-has 'pdfcpu') { __tc-tool -Name 'pdfcpu' -Hint $script:PdfCpuHint } else { $null }
        $qpdf = if (-not $pdfcpu -and (__tc-has 'qpdf')) { __tc-tool -Name 'qpdf' -Hint $script:QpdfHint } else { $null }
        if (-not $pdfcpu -and -not $qpdf) {
            throw "未找到 PDF 压缩工具。推荐安装：$($script:PdfCpuHint)；或 $($script:QpdfHint)。"
        }
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = __tc-unique (Join-Path $destRoot ("{0}_optimized.pdf" -f $file.BaseName))
            try {
                if ($pdfcpu) {
                    $null = & $pdfcpu optimize -q $file.FullName $dest 2>&1
                    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "pdfcpu 退出码 $LASTEXITCODE" }
                }
                else {
                    $null = & $qpdf --object-streams=generate --compress-streams=y $file.FullName $dest 2>&1
                    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "qpdf 退出码 $LASTEXITCODE" }
                }
                $newSize = (Get-Item -LiteralPath $dest).Length
                $ratio = if ($file.Length -gt 0) { '{0:+0;-0;0}%' -f (($newSize - $file.Length) * 100.0 / $file.Length) } else { '-' }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 原大小 = __tc-size $file.Length; 新大小 = __tc-size $newSize; 变化 = $ratio }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 原大小 = __tc-size $file.Length; 新大小 = ''; 变化 = $_.Exception.Message } }
        }
    }
}

function pdf-to-image {
    <#
    .SYNOPSIS
    PDF 转图片（Poppler pdftoppm；-Format png/jpg、-Dpi、-First/-Last；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateSet('png', 'jpg')][string]$Format = 'png',
        [ValidateRange(36, 600)][int]$Dpi = 150,
        [int]$First = 0,
        [int]$Last = 0,
        [string]$OutDir = '_pdfimg',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions @('.pdf') -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到 PDF 文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_pdfimg'
        $range = if ($First -gt 0 -or $Last -gt 0) { "第 $First-$(if ($Last -gt 0) { $Last } else { '末' }) 页" } else { '全部页' }

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 文件 = $file.Name; 目标目录 = $destRoot; 参数 = "$Format $Dpi dpi $range" }
            }
            return
        }

        $pdftoppm = __tc-tool -Name 'pdftoppm' -Hint $script:PopplerHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $prefix = Join-Path $destRoot $file.BaseName
            $args = @('-r', "$Dpi")
            if ($Format -eq 'png') { $args += '-png' } else { $args += '-jpeg' }
            if ($First -gt 0) { $args += @('-f', "$First") }
            if ($Last -gt 0) { $args += @('-l', "$Last") }
            $args += @($file.FullName, $prefix)
            try {
                $null = & $pdftoppm @args 2>&1
                if ($LASTEXITCODE -ne 0) { throw "pdftoppm 退出码 $LASTEXITCODE" }
                $count = @(Get-ChildItem -LiteralPath $destRoot -Filter ($file.BaseName + '-*') -File -ErrorAction SilentlyContinue).Count
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = "$count 张"; 目录 = $destRoot }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message; 目录 = $destRoot } }
        }
    }
}

function pdf-to-text {
    <#
    .SYNOPSIS
    PDF 转文本（Poppler pdftotext；输出到 _pdftxt；默认预览，加 -Apply 执行）。
    #>
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Position = 0)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [string]$OutDir = '_pdftxt',
        [switch]$Recurse,
        [switch]$Apply
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $files = __tc-items -InputItems $collected.ToArray() -Path $Path -Extensions @('.pdf') -Recurse:$Recurse
        if ($files.Count -eq 0) { Write-Output '没有找到 PDF 文件。'; return }
        $destRoot = __tc-outdir -OutDir $OutDir -DefaultName '_pdftxt'

        if (-not $Apply -or $WhatIfPreference) {
            foreach ($file in $files) {
                [PSCustomObject]@{ 状态 = '预览'; 文件 = $file.Name; 目标 = (Join-Path $destRoot ($file.BaseName + '.txt')) }
            }
            return
        }

        $pdftotext = __tc-tool -Name 'pdftotext' -Hint $script:PopplerHint
        New-Item -ItemType Directory -Force -Path $destRoot | Out-Null
        foreach ($file in $files) {
            $dest = __tc-unique (Join-Path $destRoot ($file.BaseName + '.txt'))
            try {
                $null = & $pdftotext -enc UTF-8 $file.FullName $dest 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $dest)) { throw "pdftotext 退出码 $LASTEXITCODE" }
                [PSCustomObject]@{ 状态 = '成功'; 文件 = $file.Name; 输出 = [System.IO.Path]::GetFileName($dest); 大小 = __tc-size (Get-Item -LiteralPath $dest).Length }
            }
            catch { [PSCustomObject]@{ 状态 = '失败'; 文件 = $file.Name; 输出 = $_.Exception.Message; 大小 = '' } }
        }
    }
}

Export-ModuleMember -Function @('doc-convert', 'pdf-info', 'pdf-merge', 'pdf-split', 'pdf-encrypt', 'pdf-compress', 'pdf-to-image', 'pdf-to-text')
