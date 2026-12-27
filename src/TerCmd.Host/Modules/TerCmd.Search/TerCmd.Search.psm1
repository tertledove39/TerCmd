# TerCmd.Search - 内置快速检索（ripgrep / fd）
# text-search：rg 搜索文本内容；file-search：fd 快速查找文件/目录（结果带 PSPath，可 | open / | reveal）。

Set-StrictMode -Version Latest

$script:RgHint = 'winget install BurntSushi.ripgrep.MSVC'
$script:FdHint = 'winget install sharkdp.fd'

function text-search {
    <#
    .SYNOPSIS
    用 ripgrep (rg) 快速搜索文本内容，输出表格：文件 / 行 / 内容（带 PSPath）。
    .EXAMPLE
    text-search 'TODO' -Include '*.cs'
    text-search 'class\s+\w+' src -First 50
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Pattern,
        [Parameter(Position = 1)][string]$Path,
        [string]$Include,
        [int]$First = 200,
        [switch]$Regex,
        [switch]$Hidden,
        [switch]$NoIgnore
    )
    $rg = __tc-tool -Name 'rg' -Hint $script:RgHint
    $args = @('--json', '--line-number')
    if (-not $Regex) { $args += '-F' }
    if ($Hidden) { $args += '--hidden' }
    if ($NoIgnore) { $args += '--no-ignore' }
    if ($Include) { $args += @('-g', $Include) }
    $args += @('--', $Pattern)
    if (-not [string]::IsNullOrWhiteSpace($Path)) { $args += $Path }
    $raw = & $rg @args 2>&1
    $code = $LASTEXITCODE
    if ($code -gt 1) {
        $detail = (@($raw | ForEach-Object { [string]$_ }) -join ' ')
        Write-Error "rg 失败（退出码 $code）：$detail"
        return
    }
    $cwd = (Get-Location).ProviderPath
    $rows = [System.Collections.Generic.List[object]]::new()
    foreach ($line in $raw) {
        $text = [string]$line
        if (-not $text.StartsWith('{')) { continue }
        try { $evt = $text | ConvertFrom-Json -Depth 10 } catch { continue }
        if ($evt.type -ne 'match') { continue }
        $pathText = [string]$evt.data.path.text
        $full = if ([System.IO.Path]::IsPathRooted($pathText)) { $pathText } else { Join-Path $cwd $pathText }
        $rows.Add([PSCustomObject]@{
            文件   = $pathText
            行     = $evt.data.line_number
            内容   = ([string]$evt.data.lines.text).TrimEnd("`r", "`n")
            路径   = $full
            PSPath = $full
        })
        if ($rows.Count -ge $First) { break }
    }
    if ($rows.Count -eq 0) { Write-Output '没有匹配项。'; return }
    $rows
}

function file-search {
    <#
    .SYNOPSIS
    用 fd 快速查找文件/目录，输出表格：序号/名称/路径/类型/大小/修改时间（带 PSPath，可 | open）。
    .EXAMPLE
    file-search '\.sln$'
    file-search '\.cs$' src -Type file -Extension cs
    #>
    [CmdletBinding()]
    param(
        [Parameter(Position = 0)][string]$Pattern,
        [Parameter(Position = 1)][string]$Path,
        [string[]]$Extension,
        [ValidateSet('all', 'file', 'folder')][string]$Type = 'all',
        [int]$First = 200,
        [switch]$Regex,
        [switch]$Hidden,
        [switch]$NoIgnore
    )
    $fd = __tc-tool -Name 'fd' -Hint $script:FdHint
    $args = @('--color', 'never', '--absolute-path')
    if (-not $Regex) { $args += '-F' }
    if ($Hidden) { $args += '--hidden' }
    if ($NoIgnore) { $args += '--no-ignore' }
    if ($Type -eq 'file') { $args += @('-t', 'f') }
    elseif ($Type -eq 'folder') { $args += @('-t', 'd') }
    foreach ($ext in $Extension) { $args += @('-e', $ext.TrimStart('.')) }
    if (-not [string]::IsNullOrWhiteSpace($Pattern)) { $args += @('--', $Pattern) }
    if (-not [string]::IsNullOrWhiteSpace($Path)) { $args += $Path }
    $raw = & $fd @args 2>&1
    $code = $LASTEXITCODE
    if ($code -gt 1) {
        $detail = (@($raw | ForEach-Object { [string]$_ }) -join ' ')
        Write-Error "fd 失败（退出码 $code）：$detail"
        return
    }
    $index = 0
    foreach ($line in $raw) {
        $full = [string]$line
        if ([string]::IsNullOrWhiteSpace($full)) { continue }
        $item = Get-Item -LiteralPath $full -ErrorAction SilentlyContinue
        if ($null -eq $item) { continue }
        $index++
        $isDir = $item -is [System.IO.DirectoryInfo]
        [PSCustomObject]@{
            序号     = $index
            名称     = $item.Name
            路径     = $item.FullName
            类型     = if ($isDir) { '目录' } else { '文件' }
            大小     = if ($isDir) { '' } else { __tc-size $item.Length }
            修改时间 = $item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
            PSPath   = $item.FullName
        }
        if ($index -ge $First) { break }
    }
    if ($index -eq 0) { Write-Output '没有匹配项。'; return }
}

Export-ModuleMember -Function @('text-search', 'file-search')
