# TerCmd.Data - 内置结构化数据处理（jq / Miller）
# json-query：jq 过滤 JSON；data-filter / data-stats：Miller 过滤与统计（CSV/TSV/JSON）。

Set-StrictMode -Version Latest

$script:JqHint = 'winget install jqlang.jq'
$script:MlrHint = '下载 Miller 便携版 mlr.exe 放入软件目录 tools\（或 winget search miller）'

function script:Read-DataInput {
    param(
        [object[]]$InputObject,
        [string]$Path,
        [string]$ToolName,
        [string]$ToolHint
    )
    $text = $null
    if ($null -ne $InputObject -and $InputObject.Count -gt 0) {
        $parts = [System.Collections.Generic.List[string]]::new()
        foreach ($item in $InputObject) {
            if ($null -eq $item) { continue }
            if ($item -is [string]) { $parts.Add($item) }
            else { $parts.Add(($item | ConvertTo-Json -Depth 20 -Compress)) }
        }
        $text = $parts -join "`n"
    }
    elseif (-not [string]::IsNullOrWhiteSpace($Path)) {
        if (-not (Test-Path -LiteralPath $Path)) {
            throw "找不到文件：$Path"
        }
        $text = Get-Content -LiteralPath $Path -Raw
    }
    else {
        throw "需要 -Path 文件，或通过管道输入数据（例如 Get-Content data.json | ...）"
    }
    return $text.TrimEnd("`r", "`n")
}

function json-query {
    <#
    .SYNOPSIS
    用 jq 过滤/转换 JSON（-Filter 例如 '.items[] | .name'；结果是 JSON 时自动解析为对象/表格）。
    .EXAMPLE
    json-query '.items[] | .name' data.json
    Get-Content package.json | json-query '.dependencies'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Filter,
        [Parameter(Position = 1)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [switch]$Raw
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $jq = __tc-tool -Name 'jq' -Hint $script:JqHint
        $text = Read-DataInput -InputObject $collected.ToArray() -Path $Path -ToolName 'jq' -ToolHint $script:JqHint
        $out = $text | & $jq $Filter 2>&1
        $code = $LASTEXITCODE
        if ($code -ne 0) {
            Write-Error ("jq 失败（退出码 $code）：" + (($out | ForEach-Object { [string]$_ }) -join ' '))
            return
        }
        $lines = @($out | ForEach-Object { [string]$_ })
        if ($Raw) {
            $lines | ForEach-Object { $_ }
            return
        }
        $joined = $lines -join "`n"
        if ([string]::IsNullOrWhiteSpace($joined)) { return }
        try {
            $parsed = $joined | ConvertFrom-Json -Depth 64
            if ($null -ne $parsed) { $parsed }
            return
        }
        catch { }
        $lines | ForEach-Object { $_ }
    }
}

function data-filter {
    <#
    .SYNOPSIS
    用 Miller (mlr) 过滤结构化数据（-Format csv/tsv/json，-Expression 为 Miller 过滤表达式；输出表格对象）。
    .EXAMPLE
    data-filter '$amount > 100' sales.csv
    Import-Csv sales.csv | data-filter '$amount > 100'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string]$Expression,
        [Parameter(Position = 1)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateSet('csv', 'tsv', 'json')][string]$Format = 'csv'
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $mlr = __tc-tool -Name 'mlr' -Hint $script:MlrHint
        $text = Read-DataInput -InputObject $collected.ToArray() -Path $Path -ToolName 'mlr' -ToolHint $script:MlrHint
        $fmtArgs = switch ($Format) {
            'csv' { @('--icsv', '--ocsv') }
            'tsv' { @('--itsv', '--ocsv') }
            'json' { @('--ijson', '--ocsv') }
        }
        $out = $text | & $mlr @fmtArgs filter $Expression 2>&1
        $code = $LASTEXITCODE
        if ($code -ne 0) {
            Write-Error ("mlr 失败（退出码 $code）：" + (($out | ForEach-Object { [string]$_ }) -join ' '))
            return
        }
        $csv = ($out | ForEach-Object { [string]$_ }) -join "`n"
        if ([string]::IsNullOrWhiteSpace($csv)) { Write-Output '没有匹配的行。'; return }
        $csv | ConvertFrom-Csv
    }
}

function data-stats {
    <#
    .SYNOPSIS
    用 Miller (mlr) 统计数值列（count/sum/mean/min/max），按 -Columns 指定列名。
    .EXAMPLE
    data-stats amount sales.csv
    data-stats amount,quantity -Format json data.json
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)][string[]]$Columns,
        [Parameter(Position = 1)][string]$Path,
        [Parameter(ValueFromPipeline)][object]$InputObject,
        [ValidateSet('csv', 'tsv', 'json')][string]$Format = 'csv'
    )
    begin { $collected = [System.Collections.Generic.List[object]]::new() }
    process { if ($null -ne $InputObject) { $collected.Add($InputObject) } }
    end {
        $mlr = __tc-tool -Name 'mlr' -Hint $script:MlrHint
        $text = Read-DataInput -InputObject $collected.ToArray() -Path $Path -ToolName 'mlr' -ToolHint $script:MlrHint
        $fmtArgs = switch ($Format) {
            'csv' { @('--icsv', '--ocsv') }
            'tsv' { @('--itsv', '--ocsv') }
            'json' { @('--ijson', '--ocsv') }
        }
        $cols = ($Columns -join ',')
        $out = $text | & $mlr @fmtArgs stats1 -a 'count,sum,mean,min,max' -f $cols 2>&1
        $code = $LASTEXITCODE
        if ($code -ne 0) {
            Write-Error ("mlr 失败（退出码 $code）：" + (($out | ForEach-Object { [string]$_ }) -join ' '))
            return
        }
        $csv = ($out | ForEach-Object { [string]$_ }) -join "`n"
        if ([string]::IsNullOrWhiteSpace($csv)) { Write-Output '没有统计结果。'; return }
        $csv | ConvertFrom-Csv
    }
}

Export-ModuleMember -Function @('json-query', 'data-filter', 'data-stats')
