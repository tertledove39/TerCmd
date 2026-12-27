# TerCmd.Common - 内置模块共享助手（内部使用）
# 提供：外部工具定位、文件项解析、输出目录/唯一路径、大小/时长格式化。
# 约定：外部工具先查 PATH（含软件目录 tools\），缺失时抛出带安装提示的错误。

Set-StrictMode -Version Latest

function __tc-tool {
    param(
        [Parameter(Mandatory)][string]$Name,
        [string]$Hint = ''
    )
    $cmd = Get-Command -Name $Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $cmd) {
        $extra = if ($Hint) { " 推荐安装：$Hint。" } else { '' }
        throw "未找到外部工具 '$Name'。${extra}也可把便携版放入软件目录的 tools\ 后执行 reload-path；用 tools 查看状态。"
    }
    return $cmd.Source
}

function __tc-has {
    param([Parameter(Mandatory)][string]$Name)
    return $null -ne (Get-Command -Name $Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1)
}

function __tc-items {
    param(
        [object[]]$InputItems,
        [string]$Path,
        [string[]]$Extensions,
        [switch]$Recurse
    )
    $results = [System.Collections.Generic.List[System.IO.FileInfo]]::new()
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $exts = @()
    if ($Extensions -and $Extensions.Count -gt 0) {
        $exts = @($Extensions | ForEach-Object { $_.ToLowerInvariant() })
    }

    if ($null -ne $InputItems -and $InputItems.Count -gt 0) {
        foreach ($entry in $InputItems) {
            if ($null -eq $entry) { continue }
            if ($entry -is [System.IO.FileSystemInfo]) {
                if ($entry -is [System.IO.FileInfo]) {
                    $file = $entry
                }
                else {
                    continue
                }
            }
            elseif ($entry.PSObject.Properties['PSPath']) {
                $p = [string]$entry.PSPath
                if (-not (Test-Path -LiteralPath $p -PathType Leaf)) { continue }
                $file = Get-Item -LiteralPath $p
            }
            else {
                $raw = [string]$entry
                foreach ($hit in (Get-Item -Path $raw -ErrorAction SilentlyContinue)) {
                    if ($hit -is [System.IO.FileInfo]) {
                        if ($exts.Count -eq 0 -or ($exts -contains $hit.Extension.ToLowerInvariant())) {
                            if ($seen.Add($hit.FullName)) { $results.Add($hit) }
                        }
                    }
                }
                continue
            }

            if ($exts.Count -eq 0 -or ($exts -contains $file.Extension.ToLowerInvariant())) {
                if ($seen.Add($file.FullName)) { $results.Add($file) }
            }
        }
        return ,$results.ToArray()
    }

    $root = if ([string]::IsNullOrWhiteSpace($Path)) { (Get-Location).ProviderPath } else { (Resolve-Path -LiteralPath $Path -ErrorAction Stop).ProviderPath }
    if (Test-Path -LiteralPath $root -PathType Leaf) {
        $file = Get-Item -LiteralPath $root
        if ($exts.Count -eq 0 -or ($exts -contains $file.Extension.ToLowerInvariant())) { $results.Add($file) }
        return ,$results.ToArray()
    }

    foreach ($item in (Get-ChildItem -LiteralPath $root -File -Recurse:$Recurse -ErrorAction SilentlyContinue)) {
        if ($exts.Count -eq 0 -or ($exts -contains $item.Extension.ToLowerInvariant())) {
            if ($seen.Add($item.FullName)) { $results.Add($item) }
        }
    }
    return ,$results.ToArray()
}

function __tc-outdir {
    param([string]$OutDir, [string]$DefaultName)
    $raw = if ([string]::IsNullOrWhiteSpace($OutDir)) { Join-Path (Get-Location).ProviderPath $DefaultName } else { $OutDir }
    if (-not [System.IO.Path]::IsPathRooted($raw)) {
        $raw = Join-Path (Get-Location).ProviderPath $raw
    }
    return [System.IO.Path]::GetFullPath($raw)
}

function __tc-unique {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return $Path }
    $dir = [System.IO.Path]::GetDirectoryName($Path)
    $base = [System.IO.Path]::GetFileNameWithoutExtension($Path)
    $ext = [System.IO.Path]::GetExtension($Path)
    $i = 1
    while ($true) {
        $candidate = [System.IO.Path]::Combine($dir, "${base}_${i}${ext}")
        if (-not (Test-Path -LiteralPath $candidate)) { return $candidate }
        $i++
    }
}

function __tc-size {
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

function __tc-time {
    param([double]$Seconds)
    if ($Seconds -le 0) { return '-' }
    $ts = [TimeSpan]::FromSeconds([Math]::Round($Seconds))
    if ($ts.TotalHours -ge 1) { return $ts.ToString('hh\:mm\:ss') }
    return $ts.ToString('mm\:ss')
}

Export-ModuleMember -Function @('__tc-tool', '__tc-has', '__tc-items', '__tc-outdir', '__tc-unique', '__tc-size', '__tc-time')
