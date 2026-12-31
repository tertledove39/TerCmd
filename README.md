# TerCmd

AI 增强的全屏半透明命令台：双击 `~` 唤出、ESC 隐藏，用 PowerShell 语法组合命令，用 `ai` 把自然语言变成**强类型对象**继续走管道。

> 状态：M0–M3 纵向切片可运行（覆盖层 + 字符网格终端 + 托管 PowerShell 7.6 + `ai` 强类型对象），常驻后台、`~~` 秒显、ESC 收回、会话不丢。

## 构建与运行

```powershell
# 构建
dotnet build TerCmd.slnx

# 或一键：杀掉旧实例 -> 构建 -> 启动（启动时展开终端，便于确认）
.\scripts\run.ps1
```

无头模式（脚本/CI 可调用）：

```powershell
$hostExe = "src\TerCmd.Shell\bin\Debug\net10.0-windows\host\TerCmd.Host.exe"
& $hostExe run "Get-ChildItem | Select-Object -First 5"
& $hostExe run "ai '给这个目录起个名字' -As @{ Name='string'; Reason='string' } | ConvertTo-Json"
```

首次运行会生成 `%APPDATA%\TerCmd\config.json`、`history.txt`、`shell.log`。

## 环境要求

- Windows 10 1809+ / Windows 11
- .NET 10 SDK（`dotnet --list-sdks` 可见 10.x）
- 无需单独安装 PowerShell：后端通过 `Microsoft.PowerShell.SDK 7.6.10` 进程内托管（本机装有 pwsh 7.6 时可直接复用其模块目录）

## 启动与唤出

```powershell
# 启动（会在桌面弹出终端，便于确认已启动；ESC 即隐藏到后台）
.\scripts\run.ps1

# 创建桌面快捷方式「TerCmd 唤出」（一键唤出，最可靠）
.\scripts\install-shortcut.ps1
```

应用是**常驻后台**的：启动后进程不会退出，句柄与终端会话一直保留。

> **安装版位置**：`%LOCALAPPDATA%\Programs\TerCmd\`（桌面快捷方式「TerCmd 唤出」指向它；`install-shortcut.ps1` 会优先使用安装版）。`run.ps1` 用于开发构建并从源码目录启动。归档目录位于软件目录下的 `archive\`。
>
> ⚠ 请从桌面快捷方式、开始菜单或正常的资源管理器/终端启动 TerCmd。若由**沙箱/受限环境**启动（进程为低完整性级别 Low IL），系统会阻止它调起 Word、PDF 阅读器等程序（报"权限等级不一致/拒绝访问"）；TerCmd 检测到 Low IL 时会在启动时以及 `open` 失败时明确提示。

唤出方式（任选其一）：

| 方式 | 说明 |
|---|---|
| 双击 `~` | 全局，无需聚焦；两次按下间隔 ≤700ms |
| `Ctrl+Alt+Space` | 备用全局热键（`Ctrl+Alt+T` 被占用时自动选择空闲组合，实际组合见托盘气泡/`shell.log`） |
| 双击桌面「TerCmd 唤出」 | 最可靠：无论热键是否生效都能唤出；重复双击不会新开进程 |
| 再次运行 exe / `run.ps1` | 会通知已驻留实例显示终端，然后自身退出 |

`ESC` 隐藏到后台；隐藏后桌面完全恢复，终端历史、cwd、PowerShell 会话全部保留。

## 操作

| 按键 | 作用 |
|---|---|
| 双击 `~` / `Ctrl+Alt+Space` | 立刻唤出覆盖层 |
| `ESC` | 隐藏到后台（会话完全保留） |
| `Enter` | 执行命令 |
| 中文输入法（微软拼音等） | 直接输入；候选窗跟随输入栏光标；拼音组合期间的 Esc/回车/空格/字母只由输入法处理，不会触发隐藏/提交/补全；切换输入法或候选窗弹出不会让覆盖层消失 |
| `Tab` / `Shift+Tab` | 自动补全（命令、参数、路径、变量、模块函数；多候选时循环，反向循环用 Shift+Tab；也补全 `task-list`/`archive`/`exit` 等前端命令） |
| `↑` / `↓` | 历史命令 |
| `Ctrl+C` | 取消正在执行的命令 / 清空输入 / 复制选区 |
| `Ctrl+Shift+C` | 复制选中文本 |
| `Ctrl+V` | 粘贴（多行折叠为空格） |
| `Ctrl+L` / `clr` / `cls` / `clear` | 清空屏幕并打印标识横幅（历史继续写入存档） |
| 滚轮 / `PageUp` / `PageDown` | 滚动回看 |

## 多任务（标签页）

每个任务是一个独立的标签页，有**独立的 PowerShell 会话、屏幕内容、输入历史、清屏横幅终端编号和存档文件**。

| 命令 | 作用 |
|---|---|
| `task1` / `task2` / `task3` … | 切换到对应任务；不存在时自动新建 |
| `task-list`（或 `tasks`） | 列出任务：任务号、终端编号、状态、创建时间、目录（`*` 为当前任务） |
| `task-close [N]` | 关闭指定任务（默认当前任务），至少保留一个 |

切换到旧任务时，之前的输出、cwd、运行中的命令状态全部保留；后端崩溃自动重启后各任务重新连接。

## 清屏横幅与历史存档

清屏（`clr` / `cls` / `clear` / `Clear-Host` / `Ctrl+L`）后，输出区顶部会打印一行终端标识：

```
TerCmd 0.1.0  T-A1B2  2026-12-07 18:02:31
```

- `0.1.0`：程序版本
- `T-A1B2`：本次运行的终端编号（每次启动随机生成）
- 时间戳：本次清屏时间

**历史不会因为清屏而丢失**：每次运行都会把完整终端记录（命令、输出、表格、清屏标记）实时写入存档文件。

| 命令 | 作用 |
|---|---|
| `archive` / `arch` | 列出最近 20 个存档（文件名 / 大小 / 修改时间），并显示当前终端存档路径 |
| `archive <文件名片段>` | 查看匹配的存档内容（最多显示前 300 行） |

存档位置：**软件目录**（与 `TerCmd.Shell.exe` 同级）的 `archive\` 下，例如
`src\TerCmd.Shell\bin\Debug\net10.0-windows\archive\T1-5039_20260717_173640.log`。
不写入 `%APPDATA%`。每个任务独立一个文件，文件名前缀就是该任务的终端编号。

托盘：显示 / 隐藏 / 重启后端 / 退出。输入 `exit` 或 `quit` 退出（关闭窗口不会退出程序）。

## 命令语言

完全兼容 PowerShell 语法，新增：

```powershell
# 输入 help 查看常用命令、别名及其解析结果
help
help ls        # 单个命令：别名 → 真实命令、参数、说明
help ai        # ai 的完整用法与 -As 类型说明
help find      # Lertaro 语法搜索用法

# Lertaro 语法搜索文件（模糊跳跃/!排除/'精确/^前缀/$后缀/|或/盘符/路径/二次过滤）
find ltr                 # 模糊匹配
find ^IMG !.png$ 2024    # 前缀、排除、包含
find report :@doc,M-     # 文档类、按修改时间倒序
lertaro 财务报表         # 把查询交给 Lertaro 快速搜索窗口

# 打开搜索结果（结果带 序号 列）
find README                  # 只列结果
find README -Open            # 用默认程序打开第 1 个
find README -Open -Index 3   # 打开第 3 个
find README -Reveal          # 在资源管理器中定位
find README | Select-Object -First 1 | open    # 管道方式（文件→默认程序；目录→进入目录）
find README | Select-Object -First 1 | reveal  # 管道方式定位（Shell API；不可用时进入所在目录）
find README | Get-Item       # 转成真实 FileInfo 继续管道
# find 默认跳过 AppData / Windows / Program Files / node_modules / .git / .vs / .vscode / bin / obj 等大目录（快很多），
# 需要连它们一起搜时加 -All；搜索中 Ctrl+C 可取消；只按文件名找文件优先用 file-search（fd，更快）

# 目录与文件：open <目录> 直接进入该目录（等同 cd，不依赖资源管理器）；open <文件> 用默认程序打开。
# 失焦自动隐藏：覆盖层失去焦点（Alt+Tab、点击其它窗口、打开外部程序）时自动退回后台，
#   按 ~~ 或备用热键（默认 Ctrl+Alt+Space）立即唤回；配置 shell.hideOnFocusLost 默认 true，可设 false 常显。

# ai <prompt> [-As 类型]
ai "用一个词形容这个项目并给出信心分数" -As @{ Word='string'; Confidence='int' }

# 管道输入作为上下文，每个对象调用一次
Get-Content app.log | ai "找出异常行" -As @{ Line='string'; Reason='string' }

# 类型化结果继续参与管道
Get-ChildItem *.md | ai "概括内容" -As @{ File='string'; Summary='string' } |
    Where-Object { $_.Summary.Length -gt 20 } |
    Sort-Object File

# -As 其他形态
ai "..." -As 'json'        # 任意 JSON -> PSCustomObject
ai "..." -As 'string[]'    # 字符串数组
ai "..." -As [int]         # CLR 类型
ai "..." -Schema .\schema.json
```

要点：

- `-As @{...}` 会生成 JSON Schema，优先走结构化输出（`json_schema` strict），失败自动降级并在校验不过时回喂重试
- 结果自带属性类型，可直接 `.Name`、`Where-Object`、`Sort-Object`
- 默认 `provider=mock`（离线、确定性的 schema 示例数据），配好真实 provider 后即为真实模型：

```jsonc
// %APPDATA%\TerCmd\config.json
"ai": {
  "provider": "openai-compatible",
  "baseUrl": "https://api.deepseek.com/v1",
  "model": "deepseek-chat",
  "apiKeyEnv": "TERCMD_AI_API_KEY"
}
```

```powershell
$env:TERCMD_AI_API_KEY = "sk-..."   # 重启 TerCmd 后生效
```

## 批处理与工具（内置模块）

内置模块随 TerCmd 自动加载（源码在 `src/TerCmd.Host/Modules/`，纯 PowerShell，改完重新构建即可，无需改 C#）：`TerCmd.Batch`（批处理命令）和 `TerCmd.Session`（`tools` / `reload-path`）。

```powershell
# 图片（需要 magick；oxipng / exiftool 可选）
find *.png | img-resize -MaxWidth 1600          # 默认：只输出预览表格，不改文件
find *.png | img-resize -MaxWidth 1600 -Apply   # 确认后执行，输出到 _resized，不覆盖原文件
find *.jpg | img-convert webp -Apply            # 转换到 _converted
find *.png | img-compress -Apply                # 压缩到 _compressed
find *.jpg | img-watermark "TerCmd" -Apply      # 加文字水印
find *.jpg | img-strip -Apply                   # 清除 EXIF/GPS 元数据
img-info *.png                                  # 查看尺寸/格式/大小

# 文件（纯 PowerShell，无需外部工具）
ren old.txt new.txt                             # 单个重命名（Rename-Item，目录同理；批量用 file-rename）
find *.log | file-rename -Prefix 2026-          # 预览
find *.log | file-rename -Prefix 2026- -Apply   # 执行
Get-ChildItem -File | file-organize -By category -Apply   # 按分类归档（-By ext|year-month|date，-Copy 复制）
file-dedup -Recurse                             # 只列出重复项
file-dedup -Recurse -Quarantine -Apply          # 隔离到 _duplicates
file-pack . -Apply                              # 打包为 zip（-ByFolder / -Format 7z）
```

**行为约定**：会修改文件的命令**默认只输出预览表格（状态=预览）**，不会改动任何文件；确认后加 `-Apply` 才执行；`-WhatIf` 同样为预览。输出默认写入新目录（`_resized` / `_converted` / `_compressed` / `_watermarked` / `_stripped` / `_duplicates` / `_archives`），目标已存在时自动改名，**不覆盖原文件**；单个文件失败不影响整批。

**外部工具与 `tools\` 目录**：把便携版 `magick.exe`、`ffmpeg.exe`、`7z.exe` 等放进**软件目录**的 `tools\` 文件夹（与 `TerCmd.Shell.exe` 同级，首次启动自动创建），该目录会被放到会话 PATH 最前面：

```powershell
tools              # 探测工具：名称/状态/路径/安装提示，并显示 tools 目录
tools -Detailed    # 额外显示版本
reload-path        # 放入新工具后刷新 PATH 并重新加载内置模块
```

会话初始化还会统一设置 **UTF-8**（`[Console]::OutputEncoding`、`$OutputEncoding`、`Out-File` 默认编码、`PYTHONIOENCODING`），避免中文输出乱码。`help img-resize` 等可查看每个命令的参数与行为说明。

### 音视频 / 照片 / 文档 PDF / 数据 / 下载 / 快速检索

内置模块扩展（源码 `src/TerCmd.Host/Modules/TerCmd.{Common,Media,Photo,Doc,Data,Net,Search}`，同样遵循「默认预览，`-Apply` 执行」；`help <命令>` 可看参数与示例）：

| 类别 | 命令 | 说明 |
|---|---|---|
| 图片 | `img-crop` / `img-rotate` / `img-join` / `img-removebg` | 裁剪、旋转、拼接、按背景色去背景（ImageMagick）；`img-compress` 会优先用 oxipng / jpegoptim / cwebp |
| 音视频 | `media-info` / `media-convert` / `media-compress` / `media-audio` / `media-clip` / `media-gif` / `media-frame` | 信息、转码、压体积、抽音频、裁剪、转 GIF、截帧（FFmpeg / ffprobe） |
| 照片 | `photo-info` / `photo-rename` / `photo-organize` / `exif-set` | 读 EXIF、按拍摄时间重命名/归档、写标签（输出副本到 `_exif`；ExifTool）；清 EXIF 用 `img-strip` |
| 文档 | `doc-convert` | Markdown / Word / HTML / EPUB / RTF / ODT / TXT / PDF 互转（Pandoc；PDF 输出需 LaTeX 引擎） |
| PDF | `pdf-info` / `pdf-merge` / `pdf-split` / `pdf-encrypt` / `pdf-compress` / `pdf-to-image` / `pdf-to-text` | 信息、合并、拆分、AES-256 加密、压缩（pdfcpu 优先、qpdf 兜底）；转图片/文本需 Poppler |
| 归档 | `file-unpack`（`-Password`、分卷 `.001`）；`file-pack` 支持 `-Password` / `-VolumeSize` | 7-Zip |
| 数据 | `json-query` / `data-filter` / `data-stats` | jq 过滤/转换 JSON；Miller 过滤/统计 CSV/TSV/JSON（支持管道输入） |
| 下载 | `net-download` / `media-download` | aria2c 批量下载；yt-dlp 下载视频/音频（`-Audio` / `-Quality 720|1080|480`） |
| 检索 | `text-search` / `file-search` | ripgrep 搜文本（文件/行/内容）、fd 查文件（带序号与 `PSPath`，可 `\| open` / `\| reveal`）；匹配默认按字面量，需要正则加 `-Regex`；也可 `help fd` / `help rg` 看外部工具本身用法 |

```powershell
find *.mp4 | media-compress -Crf 30 -Apply
find *.jpg | photo-organize -By year-month -Copy -Apply
find *.md | doc-convert docx -Apply
find *.pdf | pdf-merge -OutFile all.pdf -Apply
json-query '.dependencies' package.json
text-search TODO -Include *.cs
file-search .sln | open            # 按字面量找名字含 .sln 的文件；用正则：file-search '\.sln$' -Regex | open
file-pack photos -Format 7z -Password 123456 -VolumeSize 100m -Apply
find *.zip | file-unpack -Apply
net-download https://example.com/a.zip -Apply
```

外部工具用 `tools` 查看（`-Detailed` 显示版本），缺失项会给出 `winget` 安装提示；`reload-path` 会从注册表刷新 PATH（同时保留 `tools\` 目录优先），所以新装的工具不用重启 TerCmd。

会话初始化还会统一设置 **UTF-8**（`[Console]::OutputEncoding`、`$OutputEncoding`、`Out-File` 默认编码、`PYTHONIOENCODING`），避免中文输出乱码。`help img-resize` 等可查看每个命令的参数与行为说明。

### 文本与 Markdown（`read` / `edit`，无需外部工具）

**日常编辑直接打开编辑器**（不需要任何 `-Content` 参数）：

```powershell
edit README.md          # 用默认编辑器打开（按文件关联：.md→花笺、.txt→记事本 等）
vim README.md           # Vim（独立终端窗口；vim / vi / nvim 直接可用）
gvim README.md          # 图形版 Vim；也可以 code README.md（VS Code）、notepad notes.txt
read README.md          # 只在终端里查看（md 着色；-First/-Tail/-All/-Raw）
$env:TERCMD_EDITOR = 'code'   # 让 edit 改用指定编辑器（vim/nvim/code/notepad/任意 exe）
```

`-Content` / `-NoOpen` / `-Template` 只在**脚本或管道批量写文件**时使用：

```powershell
edit notes.md -Template                     # 新建 md + 标题模板（并打开）
edit todo.txt -Content "买牛奶" -NoOpen      # 只写入，不打开编辑器（已存在需 -Force 覆盖）
"第一行","第二行" | edit list.txt -NoOpen    # 从管道写入
```

`read` 支持 `-First N` / `-Tail N` / `-MaxLines` / `-All` / `-Raw`，自动识别 UTF-8 / UTF-16。也完全兼容 PowerShell 原生写法（`cat` / `Set-Content` / `>` / `code` 等）。

### 用 vim 等交互式程序（`term`）

TerCmd 的终端缓冲区是**行式渲染**（ANSI 颜色 / 表格 / 宽字符），不是 VT100 全屏模拟器，因此 vim/nvim/less/htop/ssh 这类需要真实控制台的程序不能在嵌入的输入行里运行。`term` 会把它们交给**新的系统终端窗口**（Windows Terminal）运行：

```powershell
vim README.md           # 直接可用（等价于 term vim README.md；需已安装：winget install vim.vim）
nvim .                  # Neovim（winget install Neovim.Neovim）
term less notes.txt
term python             # 交互式 Python
term pwsh               # 新开一个 PowerShell 窗口
```

- `vim` / `vi` / `nvim` / `gvim` / `notepad` 已内置为直接的编辑命令（`gvim`、`notepad` 不阻塞终端；`code <文件>` 用 VS Code）
- 工作目录沿用当前目录；新终端窗口获得焦点后 TerCmd 自动隐藏到后台，关闭窗口后按 `~~` / `Ctrl+Alt+Space` 返回
- 简单编辑继续用 `edit <file>`（默认编辑器）或 `read <file>` 阅读
- 工具缺失时 `term` 会给出安装提示（vim → `winget install vim.vim`，nvim → `winget install Neovim.Neovim`）

## 架构

```
TerCmd.Shell.exe (WPF 前端)  ──NamedPipe/JSON-RPC──►  TerCmd.Host.exe (后端)
  覆盖层 / 字符网格终端 / 行编辑器                      PowerShell 7.6 Runspace + 自定义 PSHost
  全局热键 / 托盘 / 配置                               ObjectRenderer / AiService / Invoke-Ai
```

细节见 [docs/DESIGN.md](docs/DESIGN.md)。

## 验证截图

| 命令 + 表格 | AI 强类型对象 |
|---|---|
| ![command](docs/screenshot-command.png) | ![ai](docs/screenshot-ai-typed.png) |

| `help` 常用命令与别名解析 |
|---|
| ![help](docs/screenshot-help.png) |

## 开发过程报告与演示

- [docs/AI-Development-Report.md](docs/AI-Development-Report.md)（Word 版：[docs/AI-Development-Report.docx](docs/AI-Development-Report.docx)）—— 记录与 AI 的主要交流信息、设计的不断完善过程、码主提出的改进想法与可实际运行的演示
- `.\scripts\demo.ps1` 一键无界面演示（9 个环节，输出写入 [docs/demo-transcript.txt](docs/demo-transcript.txt)）；`scripts/build_report_docx.py` 可从 Markdown 重新生成 Word 版报告

## 后续路线

- M4：`bg/fg/jobs`、`watch`、并行批处理、命令风险门（AI 建议命令必须先确认）
- M5：Tab 补全、语法高亮、ConPTY 透传（vim/ssh）、开机自启、设置界面
- 目前已知限制见 [docs/DESIGN.md](docs/DESIGN.md) 第 8 节
