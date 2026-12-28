# TerCmd.Text - 在终端里阅读/创建文本与 Markdown（read / edit）
# read：终端内查看 txt/md（md 做轻量着色渲染）；edit：新建/写入/打开 txt/md。
# 不依赖外部工具；Open-TerCmdPath（ShellExecute）用于打开编辑器。

Set-StrictMode -Version Latest

function script:Format-InlineMarkdown {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return $Text }
    $esc = [char]27
    $s = $Text
    $s = [regex]::Replace($s, '`([^`]+)`', { param($m) "$esc[38;5;180m" + $m.Groups[1].Value + "$esc[0m" })
    $s = [regex]::Replace($s, '\*\*([^*]+)\*\*', { param($m) "$esc[1m" + $m.Groups[1].Value + "$esc[0m" })
    $s = [regex]::Replace($s, '!\[([^\]]*)\]\(([^)]+)\)', { param($m) "$esc[90m[图片: " + $m.Groups[1].Value + "]$esc[0m $esc[90m(" + $m.Groups[2].Value + ")$esc[0m" })
    $s = [regex]::Replace($s, '\[([^\]]+)\]\(([^)]+)\)', { param($m) "$esc[36m" + $m.Groups[1].Value + "$esc[0m $esc[90m(" + $m.Groups[2].Value + ")$esc[0m" })
    $s = [regex]::Replace($s, '(?<!\*)\*([^*\s][^*]*)\*(?!\*)', { param($m) "$esc[3m" + $m.Groups[1].Value + "$esc[0m" })
    return $s
}

function read {
    <#
    .SYNOPSIS
    在终端里阅读文本或 Markdown 文件（md 标题/加粗/代码/列表/引用着色；无需外部工具）。
    .EXAMPLE
    read README.md
    read README.md -First 60
    read notes.txt -Tail 30
    read README.md -Raw
    read README.md -All
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Path,
        [int]$First = 0,
        [int]$Tail = 0,
        [switch]$All,
        [switch]$Raw,
        [switch]$NoHighlight,
        [int]$MaxLines = 600
    )
    $full = $null
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        $full = (Resolve-Path -LiteralPath $Path).ProviderPath
    }
    else {
        $found = @(Get-ChildItem -Path $Path -File -ErrorAction SilentlyContinue | Select-Object -First 2)
        if ($found.Count -eq 1) { $full = $found[0].FullName }
        elseif ($found.Count -gt 1) { Write-Error "匹配到多个文件，请写完整路径：$Path"; return }
        else { Write-Error "找不到文件：$Path"; return }
    }

    $bytes = [System.IO.File]::ReadAllBytes($full)
    if ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xFE) {
        $text = [System.Text.Encoding]::Unicode.GetString($bytes, 2, $bytes.Length - 2)
    }
    elseif ($bytes.Length -ge 2 -and $bytes[0] -eq 0xFE -and $bytes[1] -eq 0xFF) {
        $text = [System.Text.Encoding]::BigEndianUnicode.GetString($bytes, 2, $bytes.Length - 2)
    }
    else {
        $text = [System.Text.UTF8Encoding]::new($false).GetString($bytes)
        if ($text.Length -gt 0 -and $text[0] -eq [char]0xFEFF) { $text = $text.Substring(1) }
    }

    $esc = [char]27
    $name = [System.IO.Path]::GetFileName($full)
    if ($text.Length -eq 0) {
        Write-Output ("$esc[1;36m$name$esc[0m $esc[90m($full · 空文件)$esc[0m")
        return
    }

    $lines = [System.Collections.Generic.List[string]]::new()
    foreach ($item in ($text -split "`r?`n")) { $lines.Add($item) }
    if ($lines.Count -gt 0 -and $lines[$lines.Count - 1] -eq '') { $lines.RemoveAt($lines.Count - 1) }
    $total = $lines.Count
    $subset = $lines
    $truncated = $false
    if ($First -gt 0) {
        $subset = $lines.GetRange(0, [Math]::Min($First, $total))
    }
    elseif ($Tail -gt 0) {
        $start = [Math]::Max(0, $total - $Tail)
        $subset = $lines.GetRange($start, $total - $start)
    }
    elseif (-not $All -and $MaxLines -gt 0 -and $total -gt $MaxLines) {
        $subset = $lines.GetRange(0, $MaxLines)
        $truncated = $true
    }

    Write-Output ("$esc[1;36m$name$esc[0m $esc[90m($full · 共 $total 行)$esc[0m")
    $ext = [System.IO.Path]::GetExtension($full).ToLowerInvariant()
    $render = ($ext -in @('.md', '.markdown', '.mdown', '.mkd')) -and -not $Raw -and -not $NoHighlight
    $inFence = $false
    foreach ($line in $subset) {
        if (-not $render) {
            Write-Output $line
            continue
        }

        $t = [string]$line
        if ($t -match '^\s*(```|~~~)') {
            $inFence = -not $inFence
            Write-Output ("$esc[90m$t$esc[0m")
            continue
        }
        if ($inFence) {
            Write-Output ("$esc[38;5;114m$t$esc[0m")
            continue
        }
        if ($t -match '^\s{0,3}(#{1,6})\s+(.*)$') {
            $level = $matches[1].Length
            $title = $matches[2].TrimEnd('#').Trim()
            $color = if ($level -le 2) { "$esc[1;96m" } elseif ($level -eq 3) { "$esc[1;94m" } else { "$esc[1;36m" }
            $prefix = if ($level -eq 1) { '■ ' } elseif ($level -eq 2) { '▌ ' } elseif ($level -eq 3) { '▎ ' } else { '· ' }
            Write-Output ($color + $prefix + $title + "$esc[0m")
            continue
        }
        if ($t -match '^\s*[-*+]\s+(.*)$') {
            Write-Output ("  $esc[36m•$esc[0m " + (Format-InlineMarkdown $matches[1]))
            continue
        }
        if ($t -match '^\s*(\d+)[.)]\s+(.*)$') {
            Write-Output ("  $esc[36m$($matches[1]).$esc[0m " + (Format-InlineMarkdown $matches[2]))
            continue
        }
        if ($t -match '^\s*>\s?(.*)$') {
            Write-Output ("$esc[90m│$esc[0m " + (Format-InlineMarkdown $matches[1]))
            continue
        }
        if ($t -match '^\s*([-*_]\s*){3,}$') {
            Write-Output ("$esc[90m" + ('─' * 40) + "$esc[0m")
            continue
        }
        if ($t -match '^\s*\|.*\|\s*$') {
            Write-Output ("$esc[90m$t$esc[0m")
            continue
        }
        Write-Output (Format-InlineMarkdown $t)
    }

    if ($truncated) {
        Write-Output ("$esc[90m… 已显示前 $MaxLines 行（共 $total 行）；继续看：read '$full' -First N / -Tail N / -All$esc[0m")
    }
}

function edit {
    <#
    .SYNOPSIS
    新建/写入/打开文本或 Markdown 文件（UTF-8；默认用系统默认编辑器打开）。
    .EXAMPLE
    edit notes.txt                            # 不存在则创建空文件并打开
    edit 笔记.md -Template                     # 新建 md 并写入标题模板
    edit notes.md -Content "# 标题`n正文"      # 新建并写入内容（已存在需 -Force）
    edit todo.txt -Content "买牛奶" -NoOpen     # 只写入，不打开编辑器
    "第一行","第二行" | edit list.txt -NoOpen   # 从管道写入（已存在需 -Force）
    edit README.md                            # 已存在：直接打开编辑器
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Path,
        [Parameter(Position = 1)][string]$Content,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [switch]$Force,
        [switch]$NoOpen,
        [switch]$Template
    )
    begin { $pipe = [System.Collections.Generic.List[string]]::new() }
    process { if ($null -ne $InputObject) { $pipe.Add([string]$InputObject) } }
    end {
        $esc = [char]27
        if (-not [System.IO.Path]::IsPathRooted($Path)) {
            $Path = Join-Path (Get-Location).ProviderPath $Path
        }
        $full = [System.IO.Path]::GetFullPath($Path)
        if (Test-Path -LiteralPath $full -PathType Container) { Write-Error "这是一个目录：$full"; return }
        $exists = Test-Path -LiteralPath $full -PathType Leaf
        $text = $null
        if ($PSBoundParameters.ContainsKey('Content')) { $text = $Content }
        elseif ($pipe.Count -gt 0) { $text = ($pipe -join "`n") }
        $providedContent = ($null -ne $text)
        if ($exists -and $providedContent -and -not $Force) {
            Write-Error "文件已存在：$full（覆盖请加 -Force；只打开编辑请去掉 -Content）"
            return
        }

        $ext = [System.IO.Path]::GetExtension($full).ToLowerInvariant()
        $isMd = $ext -in @('.md', '.markdown', '.mdown', '.mkd')
        if (-not $exists) {
            $dir = [System.IO.Path]::GetDirectoryName($full)
            if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
            if (-not $providedContent) {
                if ($Template) {
                    $title = [System.IO.Path]::GetFileNameWithoutExtension($full)
                    $text = if ($isMd) { "# $title`n`n" } else { "$title`n`n" }
                }
                else { $text = '' }
            }
            $write = if ($text.Length -gt 0 -and -not $text.EndsWith("`n")) { $text + "`n" } else { $text }
            [System.IO.File]::WriteAllText($full, $write, [System.Text.UTF8Encoding]::new($false))
            if ($write.Length -gt 0) {
                Write-Output ("$esc[32m已创建并写入：$full$esc[0m（UTF-8，$(($write -split "`n").Count - 1) 行）")
            }
            else {
                Write-Output ("$esc[32m已创建：$full$esc[0m（空文件，UTF-8）")
            }
        }
        elseif ($providedContent) {
            $write = if ($text.Length -gt 0 -and -not $text.EndsWith("`n")) { $text + "`n" } else { $text }
            [System.IO.File]::WriteAllText($full, $write, [System.Text.UTF8Encoding]::new($false))
            Write-Output ("$esc[32m已写入：$full$esc[0m（UTF-8，$(($write -split "`n").Count - 1) 行）")
        }

        if (-not $NoOpen) { Open-WithEditor -Path $full }
    }
}

function script:Open-WithEditor {
    param([string]$Path)
    $editor = $env:TERCMD_EDITOR
    if (-not [string]::IsNullOrWhiteSpace($editor)) {
        $name = $editor.Trim().ToLowerInvariant()
        switch -Regex ($name) {
            '^(vim|vi)$' { term vim $Path; return }
            '^nvim$' { term nvim $Path; return }
            '^nano$' { term nano $Path; return }
            default {
                $cmd = Get-Command -Name $editor.Trim() -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
                if ($cmd) {
                    Start-Process -FilePath $cmd.Source -ArgumentList ('"' + $Path + '"')
                    return
                }
                Write-Warning "TERCMD_EDITOR 指定的编辑器 '$editor' 未找到，改用文件的默认关联程序。"
            }
        }
    }
    Open-TerCmdPath -Path $Path
}

Export-ModuleMember -Function @('read', 'edit')
