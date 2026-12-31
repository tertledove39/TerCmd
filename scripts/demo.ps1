param(
    [string]$HostExe,
    [string]$WorkDir = (Join-Path ([System.IO.Path]::GetTempPath()) 'TerCmdDemo'),
    [string]$TranscriptPath
)

# TerCmd 一键演示（无界面）：用真实的 Host 进程跑一遍核心能力，并把去掉 ANSI 的输出写入 docs\demo-transcript.txt。
# 用法：
#   .\scripts\demo.ps1                 # 自动选择安装版或开发版 Host
#   .\scripts\demo.ps1 -HostExe <path> # 指定 Host
# 桌面界面演示：双击桌面「TerCmd 唤出」或运行 .\scripts\run.ps1（详见报告第 4 节）。

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $HostExe) {
    $installed = Join-Path $env:LOCALAPPDATA 'Programs\TerCmd\host\TerCmd.Host.exe'
    $dev = Join-Path $root 'src\TerCmd.Host\bin\Debug\net10.0\TerCmd.Host.exe'
    $HostExe = if (Test-Path $installed) { $installed } elseif (Test-Path $dev) { $dev } else { $null }
}
if (-not $HostExe -or -not (Test-Path -LiteralPath $HostExe)) {
    throw "找不到 TerCmd.Host.exe。请先运行 .\scripts\run.ps1 构建，或安装 %LOCALAPPDATA%\Programs\TerCmd。"
}
if (-not $TranscriptPath) { $TranscriptPath = Join-Path $root 'docs\demo-transcript.txt' }

Remove-Item -LiteralPath $WorkDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $WorkDir -Force | Out-Null

$inner = @'
Set-Location $env:TERCMD_DEMO_WORKDIR

"== 1. 会话环境 =="
"PowerShell: $($PSVersionTable.PSVersion)"
"内置模块: " + ((Get-Module TerCmd.* | Sort-Object Name | ForEach-Object { $_.Name.Substring(7) }) -join ', ')
"外部工具: magick/ffmpeg/exiftool/pandoc/pdfcpu/rg/fd/jq/mlr/7z/vim 中已找到 " + @(Get-Command magick,ffmpeg,exiftool,pandoc,pdfcpu,rg,fd,jq,mlr,7z,vim -CommandType Application -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name -Unique).Count + " 个"

""
"== 2. 帮助系统 =="
help | Select-Object -First 4

""
"== 3. 读取 / 创建 Markdown 与文本（read / edit） =="
edit welcome.md -Content "# TerCmd 演示`n`n- 在终端里**阅读** Markdown`n- 用 ``read`` 查看，用 ``vim`` / ``edit`` 编辑" -NoOpen
read welcome.md
"第一行", "第二行" | edit notes.txt -NoOpen
read notes.txt

""
"== 4. 搜索：file-search (fd) / text-search (rg) / find (Lertaro 语法) =="
file-search welcome -First 3
text-search TerCmd -Include *.md -First 3
find *.md -First 4

""
"== 5. Tab 补全（与输入栏 Tab 相同的 TabExpansion2 引擎） =="
foreach ($s in 'Get-Chi', 'img-re', 'edit wel') {
    $r = TabExpansion2 -inputScript $s -cursorColumn $s.Length
    $m = @($r.CompletionMatches | Select-Object -First 5 | ForEach-Object CompletionText)
    "  $s<Tab>  ->  " + ($m -join ' / ')
}

""
"== 6. 批处理：默认只预览，加 -Apply 才执行（file-rename / img-resize） =="
New-Item -ItemType Directory -Path files -Force | Out-Null
"a" | Set-Content files\alpha.txt
"b" | Set-Content files\beta.txt
file-rename files -Prefix demo-
file-rename files -Prefix demo- -Apply | Out-Null
"执行后: " + ((Get-ChildItem files -Name) -join ', ')
if (Get-Command magick -CommandType Application -ErrorAction SilentlyContinue) {
    $magick = (Get-Command magick -CommandType Application).Source
    & $magick -size 64x48 xc:skyblue demo.png
    img-info demo.png
    img-resize demo.png -MaxWidth 32
    img-resize demo.png -MaxWidth 32 -Apply | Out-Null
    "执行后: " + ((Get-ChildItem _resized -Name) -join ', ')
}

""
"== 7. 文档转换（Pandoc：md -> docx） =="
edit report.md -Content "# 演示报告`n`n这是一份由 TerCmd 创建的 Markdown 文档。`n`n- 第一项`n- 第二项" -NoOpen
doc-convert docx report.md -Apply

""
"== 8. AI 强类型对象（mock 离线模型：返回字段带真实 CLR 类型） =="
$ai = ai "用一句话介绍 TerCmd 并给出 1-10 的评分" -As @{ Summary = 'string'; Score = 'int' }
$ai
"类型: " + $ai.GetType().Name + "  |  Score 的类型: " + $ai.Score.GetType().Name

""
"== 9. 数据（Miller）：过滤 CSV =="
"name,amount`napple,120`nbanana,80" | Set-Content sales.csv
data-filter '$amount > 100' sales.csv

""
"演示完成"
'@

$innerPath = Join-Path $WorkDir 'demo-inner.ps1'
[System.IO.File]::WriteAllText($innerPath, $inner, [System.Text.UTF8Encoding]::new($false))
$env:TERCMD_DEMO_WORKDIR = $WorkDir

$raw = & $HostExe run "& '$innerPath'" 2>&1 | ForEach-Object { [string]$_ }
$clean = ($raw -join "`n") -replace "`e\[[0-9;]*m", ""
$header = @(
    "TerCmd 演示记录"
    "时间: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    "Host: $HostExe"
    "工作目录: $WorkDir"
    ("-" * 60)
) -join "`n"
$transcript = $header + "`n" + $clean + "`n"
[System.IO.File]::WriteAllText($TranscriptPath, $transcript, [System.Text.UTF8Encoding]::new($false))
Write-Host $transcript
Write-Host ("演示记录已写入: $TranscriptPath")
