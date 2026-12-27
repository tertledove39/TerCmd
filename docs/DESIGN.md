# TerCmd 设计文档

> 版本 0.1（M0–M3 纵向切片已实现）· .NET 10 / WPF / PowerShell 7.6 托管

## 1. 定位

TerCmd 是一个**常驻后台、`~` 双击召之即来的 AI 增强命令台**。

- 前端：全屏半透明 WPF 覆盖层，自研字符网格终端 + 行编辑器
- 后端：独立进程托管 PowerShell 7.6 引擎，执行所有命令与管道
- 语言：完全兼容 PowerShell 语法，并内置 `ai <prompt> -As <类型>` 返回**强类型对象**继续参与管道
- 目标：用简单命令组合完成批量任务，同时保留 PowerShell 的全部能力

## 2. 架构

```
┌──────────────── TerCmd.Shell.exe（WPF 前端）───────────────────────────┐
│ OverlayWindow（半透明全屏，ESC 隐藏 / 双击 ~ 唤出 / 亚克力模糊降级）      │
│ TerminalControl（字符网格渲染、VT 解析、表格排版、选区、滚动）            │
│ 行编辑器（历史 / 多行粘贴 / 语法回声 / 光标 + IME 输入）                  │
│ GlobalHotkey（WH_KEYBOARD_LL 双击检测）  TrayIcon  ShellLog             │
│ HostClient ── NamedPipe NDJSON JSON-RPC 2.0（双向流式）                  │
└──────────────────────────────────┬──────────────────────────────────────┘
                                   │ \\.\pipe\tercmd-<user>-<guid>
┌──────────────────────────────────┴──────────────────────────────────────┐
│ TerCmd.Host.exe（后端，独立进程、独立依赖闭包）                          │
│ SessionManager：会话表 + RPC 请求分发                                   │
│ PwshSession：Runspace + 自定义 PSHost + 流映射 + 取消                   │
│ ObjectRenderer：PSObject → 表格/文本渲染指令                             │
│ AiService：provider 抽象 / JSON Schema / 校验修复重试 / 流式             │
│ Cmdlets：Invoke-Ai（别名 ai）                                            │
└─────────────────────────────────────────────────────────────────────────┘
```

**为什么两个进程**：AI 生成的脚本可能让引擎崩溃，进程隔离保证覆盖层存活并可一键重启后端；同时后端天然支持无头形态 `TerCmd.Host.exe run "<script>"`，可被脚本/CI 调用。

**依赖闭包**：Shell 与 Host 依赖图不同（Host 需要 PowerShell SDK 的 ~100 个包）。构建时把 Host 的完整输出拷贝到 `TerCmd.Shell/bin/.../host/`，Shell 从该目录启动后端，避免共享目录的依赖冲突（曾因缺 `System.DirectoryServices.dll` 导致会话初始化失败）。

## 3. 前端

### 3.0 常驻生命周期（核心交互）

```
启动 ──► 直接进入「后台驻留态」（窗口不可见、点击穿透、无焦点，进程常驻）
          ▲                                   │
          │ ESC                               │ 双击 ~（全局捕获）
          └──────────── 前台态（半透明覆盖层）◄┘
```

- **永不自动退出**：`ShutdownMode=OnExplicitShutdown`，关闭窗口（Alt+F4 等）被拦截并转为隐藏；只有托盘「退出」或输入 `exit/quit` 才真正退出
- **默认挂起在后台**：带 `--background` 参数启动（开机自启用）时不显示覆盖层；用户手动双击启动时默认展开终端以便确认已启动
- **视觉隐藏的实现**：窗口并非 `Hide()`，而是保持 `Show()` 状态但 `Opacity=0` + `WS_EX_TRANSPARENT`（点击穿透）+ `WS_EX_NOACTIVATE`（不抢焦点）+ 关闭亚克力模糊。原因：本环境下隐藏窗口会同时失去全局按键输入；保持"显示但完全透明"能让输入监控持续有效，且用户看到的就是普通桌面
- **秒显**：不做淡入动画，直接 `Opacity=1` + 恢复样式 + `AttachThreadInput/SetForegroundWindow` 强制前台 + 聚焦输入行
- **会话保持**：窗口只切换可见性，不销毁；后端 Runspace、滚动历史、cwd 全部保留
- **单实例**：第二次启动不新开进程，而是通过命名事件 `Local\TerCmd.ShowRequest` 通知常驻实例显示终端
- **可靠唤出兜底**：`RegisterHotKey` 注册一个系统级组合键（候选 `Ctrl+Alt+Space` → `Ctrl+Shift+Space` → `Ctrl+Alt+T` …，取第一个空闲的），不依赖 Raw Input，可 100% 唤出；桌面快捷方式同样可用

### 3.1 覆盖层窗口
- `WindowStyle=None` + `AllowsTransparency=True` + `Topmost` + `ShowInTaskbar=False`，铺满主屏（PerMonitorV2 DPI）
- `ESC` 切回后台驻留态，并把焦点还给之前的窗口
- 失焦自动隐藏（`shell.hideOnFocusLost`，**默认 `true`**）：Alt+Tab、点击其它窗口或打开外部程序导致覆盖层失去焦点时自动退回后台，避免全屏置顶窗口挡住切换后的程序；`~~` / 备用热键（Ctrl+Alt+Space）立即唤回；设 `false` 可保持常显。隐藏前有 ~120ms 稳定检查，并**忽略输入法窗口（TextInputHost/ChsIME/ctfmon/TabTip）、系统浮层（Win+Space 输入法切换、开始菜单、Alt+Tab 切换器、任务栏）与本进程窗口**，避免用中文输入法时覆盖层被误隐藏
- **中文输入法（IME）**：输入栏使用真正的 WPF `TextBox` 子控件承载文本（透明背景、无边框、终端字体/主题色），中文/日文/韩文输入法的组合文本、候选窗跟随光标、选择/粘贴/撤销都由 WPF/TSF 原生处理；`TerminalControl` 改为 `Grid`（绘制输出区 + 承载输入 `TextBox`）。按键只在 `PreviewKeyDown` 拦截 回车/Esc/Tab/↑↓/PageUp/PageDown/Ctrl+C/V/L/Shift+Insert（拼音组合期间的按键为 `Key.ImeProcessed`，不触发这些终端快捷键），其余编辑按键交给 TextBox；失焦隐藏另有 ~120ms 守卫并忽略输入法/系统浮层窗口（见上）
- **交互式终端程序（`term`）**：TerCmd 缓冲区是行式渲染，不含全屏 TUI；`term <命令> [参数...]`（TerCmd.Session）用 `wt -d <cwd> <exe> <args...>` 在新的 Windows Terminal 窗口运行 vim/nvim/less/python/ssh 等程序（缺失 `wt` 时回退 `Start-Process` 新窗口），路径带空格自动加引号；缺失程序时给出 `winget` 安装提示
- 打开路径：`Open-TerCmdPath`（cmdlet）——文件用 `ShellExecute` 默认程序打开；**目录进入终端当前目录（`Set-Location`）**；`-Reveal` 在 STA 线程上用 `SHOpenFolderAndSelectItems` 在资源管理器中选中，Shell 不可用时回退为进入所在目录。`open` / `reveal` 会话函数与 `find -Open/-Reveal` 复用该实现，不再直接启动 `explorer.exe`（在某些宿主环境下会报 0xc0000142 / 拒绝访问）
- 亚克力：`SetWindowCompositionAttribute(ACCENT_ENABLE_ACRYLICBLURBEHIND)`；进入后台时切换为 `ACCENT_DISABLED`（否则 DWM 模糊会透过透明窗口残留），失败自动降级为纯半透明
- 可选 `WDA_EXCLUDEFROMCAPTURE`（防截屏，**默认关闭**，否则截图/录屏看不到窗口）
- `WS_EX_TOOLWINDOW`（不进 Alt-Tab）+ 托盘图标（显示 / 隐藏 / 重启后端 / 退出）

### 3.2 全局热键（双击 `~`）
- **Raw Input**：`RegisterRawInputDevices(RIDEV_INPUTSINK)` 注册到覆盖层窗口，后台也能收到按键；`HwndSource` 钩子解析 `WM_INPUT` → `RAWKEYBOARD`
- 备用：另一条 12ms `GetAsyncKeyState` 轮询线程（两条通道都指向同一个"显示"动作，幂等，不会重复打开）
- 兜底：`RegisterHotKey` 注册系统组合键（默认 `Ctrl+Alt+Space`，被占用时自动顺延候选）
- 双击判定：两次 `VK_OEM_3` 按下间隔 ≤700ms（人工双击更宽松），按 `~~`/`` `` ``（带不带 Shift 都行）
- 前台态忽略：`IsForegroundState` 是 `volatile` 标志（**不能从后台线程读 WPF 属性**，否则跨线程异常被吞、热键静默失效）
- 已知：双击在其它程序中也会输入两个 `~`，这是"不吞键"的折中；后续可用钩子做按键抑制（需解决上面的回调问题）

### 3.3 终端
- `TerminalBuffer`：追加式字符网格 + 视口；`Cell{char, fg, bg, attrs}`，CJK 双宽 + 续格
- `VtParser`：SGR（16/256/truecolor）、CUP/CUU/…、ED/EL、滚动区、光标可见性、OSC 标题
- 语义选择：`LF` 按「换行 + 回车」处理（多数工具只发 `\n`），否则 PowerShell 输出会错位
- 渲染：`FrameworkElement.OnRender` 按属性分 run 用 `FormattedText` 绘制，只画可见行
- 表格块：`TableOp` 由前端按当前列宽排版（列对齐、数字右对齐、超宽截断 `…`），比 PS 固定宽度表格更贴合窗口
- **清屏横幅**：`clr` / `cls` / `clear` / `Clear-Host` 都映射到自研 `Clear-TerCmd`（发 `ClearOp`），`Ctrl+L` 走本地同一条路径。清空输出后立即打印一行
  `TerCmd <版本> <终端编号> <时间戳>`，终端编号在每次启动时随机生成（如 `T-A1B2`），便于区分多个终端/多次清屏
- 交互：滚轮/PageUp/PageDown 滚动、鼠标选区、`Ctrl+Shift+C` 复制、`Ctrl+C` 取消/清输入、`Ctrl+L` 清屏
- **选区渲染不改变文字位置**：背景与字形分两遍绘制——背景按「选区/反显/显式底色」逐格合并成矩形；字形只按「前景色 + 属性」成组，遇到宽字符单独绘制并钉在网格列上；选区只影响背景，不参与分组也不改前景色。单元格宽度取字体的精确 advance（不再四舍五入），`FormattedText` 不设 `MaxTextWidth` 防止末字换行被裁。这样选中/取消选中时同一行文字不会左右轻微位移
- **Tab 补全**：输入栏 `Tab` / `Shift+Tab` → 前端 `Completer` → IPC `session.complete` → Host 在空闲 runspace 上执行 `TabExpansion2 -inputScript -cursorColumn`，返回 `Completions / ReplacementStart / ReplacementLength`（`CommandCompletion.ReplacementIndex/Length`）；Shell 层再合并 `task-list/tasks/task-close/archive/arch/exit/quit/task<N>` 等前端命令。首次 Tab 插入首个候选，后续 Tab（或 Shift+Tab）在同一候选集合内循环；任何编辑/移动光标/提交/切换历史都会重置循环；命令运行中不请求补全。`Program.cs` 额外提供 `complete "<input>" [cursor]` 便于无界面验证

### 3.4 历史存档
- 每个任务/终端实例对应一个存档文件，实时写入完整记录（含命令回显、文本输出、表格的纯文本化、通知、清屏标记）
- 存档目录固定为**软件目录**（`AppContext.BaseDirectory`）下的 `archive\`，不写入 AppData；目录不可写时记入日志并禁用存档
- 文件名：`<终端编号>_<yyyyMMdd_HHmmss>.log`；文件头记录版本、终端编号、启动时间、PowerShell 版本与初始 cwd
- 前端命令（不走后端）：`archive` / `arch` 列出最近 20 个存档与当前任务路径；`archive <文件名片段>` 查看内容（最多 300 行）

### 3.5 多任务标签页
- 一个 WPF 覆盖层窗口内维护多个 `TerminalControl`（每个任务一个），切换时只做 `AttachTerminal` 替换，**输出缓冲、输入框文字、历史、光标、终端编号全部随任务保留**
- 每个任务映射一个后端会话 `task{N}`：独立的 Runspace、cwd、`$Error`/`$LASTEXITCODE`、AI 调用与运行状态；可并发执行
- 命令：`task<N>` 切换/新建、`task-list`（别名 `tasks`）列出任务、`task-close [N]` 关闭；均为前端拦截命令，不经过后端
- IPC 通知全部携带 `sessionId`（`exec.render` / `ai.delta` / `exec.prompt` / `exec.state`），前端按会话 id 路由到对应任务终端与存档
- 后端 `TerCmdRuntime` 由"全局单例"改为**按会话注册表**：每个 `PwshSession` 注册 `{SessionId, Emit, AiDelta}`，cmdlet 通过会话变量 `$__tercmd_sessionId` 解析自己的上下文，因此 `ai`/`clr` 在多任务下互不串扰

### 3.4 行编辑器
- 固定底部输入栏 `❯ <input>`，右侧显示 cwd / `AI 生成中…` 状态
- 历史持久化 `%APPDATA%\TerCmd\history.txt`（↑↓），`Ctrl+C` 取消运行中命令 / 清空输入，`Ctrl+V` 粘贴（多行自动折叠为空格），`Tab` 缩进
- 提交后把命令回显到滚动区再执行

## 4. 后端

### 4.1 会话
- `PwshSession` = 一个长期 Runspace（变量、cwd、模块、`$LASTEXITCODE` 持久）
- 单命令串行执行，`Ctrl+C` → `PowerShell.Stop()`；忙时拒绝新命令并提示
- 初始化：`$PSStyle.OutputRendering = 'Ansi'`、`TERM=xterm-256color`、cwd=`$HOME`；可选加载 `$PROFILE`
- **会话初始化（环境）**：UTF-8 统一设置（`[Console]::OutputEncoding/InputEncoding`、`$OutputEncoding`、`$PSDefaultParameterValues['Out-File:Encoding']=utf8`、`PYTHONIOENCODING=utf-8`）；软件目录 `tools\` 前置到 PATH（`TERCMD_ROOT`/`TERCMD_TOOLS`/`TERCMD_MODULES` 由 Host 进程环境提供，Shell 启动 Host 时把 `TERCMD_ROOT` 设为 Shell 所在目录）；每次会话启动都从注册表 Machine/User PATH 刷新一次（新装的工具免重启）；自动导入 `Modules` 下所有内置模块（`TerCmd.Common/Batch/Session/Media/Photo/Doc/Data/Net/Search`，纯 PowerShell，随构建复制到输出 `Modules/`）
- **内置模块（领域拆分）**：
  - `TerCmd.Batch`：图片 `img-info/resize/convert/compress/watermark/strip/crop/rotate/join/removebg`、文件 `file-rename/organize/dedup/pack/unpack`（pack 支持密码/分卷，unpack 支持 7z/zip/分卷）
  - `TerCmd.Media`（FFmpeg）：`media-info/convert/compress/audio/clip/gif/frame`；`media-convert` 对 webm 自动切换 VP9/Opus
  - `TerCmd.Photo`（ExifTool）：`photo-info/rename/organize`、`exif-set`（写标签输出副本）
  - `TerCmd.Doc`（Pandoc/pdfcpu/qpdf/Poppler）：`doc-convert`、`pdf-info/merge/split/encrypt/compress/to-image/to-text`（pdfcpu 优先、qpdf 兜底）
  - `TerCmd.Data`（jq/Miller）：`json-query/data-filter/data-stats`；`TerCmd.Net`（aria2c/yt-dlp）：`net-download/media-download`；`TerCmd.Search`（rg/fd）：`text-search/file-search`
  - `TerCmd.Common`：共享 `__tc-*` 助手（工具定位+安装提示、文件项解析、输出目录/唯一路径、大小/时长格式化）
  - `TerCmd.Text`（纯 PowerShell，无外部依赖）：`read`（终端内阅读 txt/md：自动识别 UTF-8/UTF-16，Markdown 轻量着色渲染标题/加粗/行内代码/链接/列表/引用/代码块，`-First/-Tail/-MaxLines/-All/-Raw`，默认 600 行截断提示）与 `edit`（新建/写入/打开 txt/md，UTF-8 无 BOM；`-Content`/`-Template`/`-NoOpen`/`-Force`，支持管道；不覆盖已有文件除非 `-Force`；打开编辑器经 `Open-TerCmdPath`）
  - 外部工具约定：先查 PATH（含 `tools\`），缺失时抛出带 `winget` 安装提示的错误；`tools` 探测表见 `TerCmd.Session`
- 模块路径：自动追加系统 PowerShell 7 模块目录与用户模块目录，兼容本机已安装模块
- **批处理命令约定**：会改文件的命令（`img-resize/img-convert/img-compress/img-watermark/img-strip`、`file-rename/file-organize/file-dedup/file-pack`）**默认只输出预览表格**（`状态=预览`），加 `-Apply` 才真正执行，`-WhatIf` 亦为预览；输出写入新目录并用唯一文件名避免覆盖原文件；`-Path`/管道均支持 `find` 结果（按 `PSPath` 解析）；外部工具（magick/oxipng/exiftool/7z）缺失时给出安装提示并指向 `tools\` + `reload-path`
- **会话内 `help` 被重写**为 `Get-TerCmdHelp`（通过初始化脚本移除原 `help` 别名后 `Set-Alias`）：无参输出常用命令 + 别名解析表 + 管道示例；`help <命令>` 用 `SessionState.InvokeCommand.GetCommand` 做真实解析，输出别名定义、解析目标、类型、参数表；`help ai` 额外输出 `-As` 用法。表格直接输出 `PSObject`，复用前端表格渲染
- 清屏：`Clear-TerCmd` cmdlet 发 `ClearOp`；初始化脚本把 `clear/cls/clr` 与 `Clear-Host` 都重绑到它（自定义 host 没有真实控制台缓冲区，必须走自己的渲染通道）
- **Lertaro 语法兼容搜索**：`Find-TerCmdItem`（别名 `find` / `lfind`）实现 Lertaro 搜索语法子集——默认模糊跳跃匹配（`ltro` 命中 `Lertaro.exe`）、`!term` 排除、`'term` 精确、`^` 前缀、`$` 后缀、`^...$` 完全匹配、`|` OR（空格 AND 优先）、引号/`\ ` 短语、盘符（`d:`）与路径（含 `\`/`/`）限定，以及二次过滤 `:@doc|img|video|audio|zip|app`、`:.ext`、`:[SCMA]-` 排序、`:F`/`:-F` 类型过滤、`:?wildcard`、`::path`；结果按匹配质量/指定键排序并输出为表格。另提供 `Open-Lertaro`（别名 `lertaro`）通过 `lertaro://search/<query>` 把查询交给 Lertaro 本体
- 搜索结果可直接操作：结果对象带 `序号` 与隐藏的 `PSPath` 属性（渲染时隐藏、管道绑定可见），`-Open [-Index n]` 打开（目录→进入目录，文件→默认程序）、`-Reveal [-Index n]` 在资源管理器中定位；`find ... | open` 与 `find ... | reveal` 走属性绑定，`find ... | Get-Item` 可转成真实 `FileInfo`

### 4.2 自定义 PSHost
- 实现 `PSHost` / `PSHostUserInterface` / `PSHostRawUserInterface`
- `$Host.UI.RawUI.WindowSize` 随窗口 resize 实时同步（前端 `ui.resize` → 后端）
- `Write-Host`/`Write-Warning`/`Write-Error`/`Write-Verbose` 走各自的 PS 流渲染；Host UI 写接口故意置空，避免与信息流重复输出
- 绕过 PS 旧格式化系统：`PowerShell.BeginInvoke` 拿原始对象，由 `ObjectRenderer` 自己渲染（目录 + 文件合并成一张表、字典 Name/Value、单对象属性表、`>500` 行提示未显示）
- 若用户显式 `Format-Table/Format-List/Format-Wide/Out-GridView`：AST 检测到后自动追加 `| Out-String -Width <cols>`，退回文本渲染

### 4.3 AI 子系统
```
ai <prompt> [-As <类型>] [-Schema <file>] [-Input <obj>] [-System] [-Model] [-Explain]
items | ai "<prompt>" -As @{ ... }      # 每个管道对象调用一次
```
- `-As` 四种形态：`@{}` 形状 / CLR 类型（反射生成 schema）/ `json|text|string|int[]…` / `-Schema` 原始 JSON Schema
- 结构化输出优先 `response_format: json_schema(strict)`；provider 不支持时自动降级 `json_object` + prompt 约束
- 校验失败自动把错误回喂重试（默认 2 次），流式 token 显示在输入栏状态区
- 类型化结果：`PSCustomObject`（属性有类型、可 `.Prop`、可继续管道）或反序列化为 CLR 类型
- Provider：OpenAI 兼容协议（OpenAI / DeepSeek / Moonshot / Ollama / 任意 baseUrl）；`mock` 为离线确定性模型（按 schema 生成合法示例），**无 Key 也能完整验证链路**
- 安全：AI 建议的命令后续版本一律先展示再确认；风险命令走 SafetyGate（M4）

### 4.4 渲染指令（Host → Shell）
```jsonc
{"kind":"text","text":"...带 ANSI..."}
{"kind":"table","columns":["模式","最后写入时间"],"rows":[["d----","2026/12/07 16:04"]]}
{"kind":"notice","text":"后端已连接","level":"success"}
{"kind":"clear"}
```

### 4.5 IPC
命名管道 + NDJSON JSON-RPC 2.0（`jsonrpc/id/method/params/result/error`），通知用于流式渲染：
`exec.render` / `exec.state` / `exec.prompt` / `ai.delta` / `host.error`；
请求：`host.hello` / `session.execute` / `session.cancel` / `ui.resize` / `session.reset`。

## 5. 目录结构

```
TerCmd.slnx
├─ src/
│  ├─ TerCmd.Contracts/     协议、DTO、渲染指令、配置模型、RpcConnection（零依赖）
│  ├─ TerCmd.Host/          后端
│  │  ├─ Ai/                AiModels, SchemaBuilder(+Validator), Mock/OpenAI 模型, AiService
│  │  ├─ Cmdlets/           Invoke-Ai（ai）
│  │  ├─ Ipc/               （管道装配在 Program）
│  │  ├─ PowerShell/        PSHost, PwshSession, ObjectRenderer, ScriptPreprocessor, Ansi
│  │  ├─ Sessions/          SessionManager
│  │  └─ Program.cs         serve / run / version
│  └─ TerCmd.Shell/         WPF 前端
│     ├─ Overlay/           OverlayWindow（窗口、亚克力、焦点）
│     ├─ Terminal/          TerminalCell, TerminalBuffer, VtParser, TerminalTheme, TerminalControl
│     ├─ Input/             （行编辑器内嵌于 TerminalControl）
│     ├─ Ipc/               HostClient（进程管理 + RPC 事件）
│     ├─ Interop/           NativeMethods, GlobalHotkey, TrayIcon
│     └─ App.xaml(.cs)      启动、会话、热键、托盘、日志
├─ docs/                    DESIGN.md、验证截图
└─ scripts/run.ps1          构建并启动
```

## 6. 配置 `%APPDATA%\TerCmd\config.json`

```jsonc
{
  "shell": { "opacity": 0.93, "acrylic": true, "fontFamily": "Cascadia Mono", "fontSize": 14,
             "hotkeyMode": "double-tilde", "hideOnFocusLost": false, "excludeFromCapture": false },
  "ai":    { "provider": "mock", "baseUrl": "https://api.deepseek.com/v1", "model": "deepseek-chat",
             "apiKeyEnv": "TERCMD_AI_API_KEY", "temperature": 0.2, "maxRepairAttempts": 2, "stream": true },
  "pwsh":  { "loadProfile": false, "maxTableRows": 500 }
}
```

## 7. 里程碑

| 阶段 | 内容 | 状态 |
|---|---|---|
| M0 | 双进程骨架、覆盖层、双击 `~`/ESC、托盘、RPC 握手、输入行 | ✅ 已实现 |
| M1 | VT 解析、字符网格、ANSI 颜色、CJK 双宽、表格排版、滚动/选区 | ✅ 已实现 |
| M2 | 托管 PS 引擎、流映射、错误渲染、取消、历史、对象渲染 | ✅ 已实现 |
| M3 | `ai` cmdlet、Shape→JSON Schema、校验修复、类型化对象、mock/OpenAI provider、流式状态 | ✅ 已实现 |
| M4 | 后台作业 `bg/fg/jobs`、`watch`、并行批处理、AST 风险门、确认 | 待做 |
| M5 | 补全（TabExpansion2）、语法高亮、ConPTY 透传（vim/ssh）、开机自启、设置界面 | 待做 |

## 8. 已知风险 / 后续

1. **热键实机验证**：已完成端到端验证——`~~` 从后台唤出、`ESC` 回到后台、再次 `~~` 唤出且会话保留；桌面恢复、进程常驻均已实测（见 README 截图与 shell.log 事件）。
2. IME 组合串：当前依赖 WPF `TextInput` 上屏文本，组合期预览尚未绘制。
3. ConPTY 透传：交互式 TTY 程序（vim/ssh）尚不支持，需 M5 用 `CreatePseudoConsole` 接通同一字符网格。
4. `Out-GridView` 等 GUI host 命令不可用；`Confirm/Read-Host` 尚未实现反向 RPC 询问。
5. `ai` 默认 mock 模式；配置真实 provider 后需联网，建议本地 Ollama 做离线验证。
6. 未提交 git 仓库（当前目录无 `.git`）。
