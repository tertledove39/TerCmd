# TerCmd：AI 编码助手实现一个桌面命令台的全过程报告

> 副标题：码主与 AI 的协作记录、设计演进、纠偏过程与可运行演示
>
> 码主 / 产品负责人：tertledove39　｜　代码实现与报告整理：DeepSeek Harness AI 编程助手　｜　成文日期：2026-12-31

---

## 0. 摘要

TerCmd 是一个运行在 Windows 上的常驻后台"召唤式"命令台：平时隐藏，双击 `~`（或 `Ctrl+Alt+Space`）从任意界面唤出半透明全屏终端，`Esc` 收回后台，会话不丢失；后端由真正的 PowerShell 7.6 会话驱动，既能跑原生命令，也能通过内置 PowerShell 模块完成图片 / 音视频 / 照片 / PDF / 文档 / 数据 / 下载 / 检索 / 文本等批处理；还能调用 AI 并把答案变成带真实 CLR 类型的对象直接参与管道。

整个项目由"码主提需求、验收、纠偏"与"AI 助手定位、实现、实机验证、写文档、提交"两个角色配合完成。本报告完整记录了这段过程：

1. **与 AI 的主要交流信息**——完整需求演化时间线（附录 A 保留关键指令原文）；
2. **设计的不断完善过程**——从双进程骨架到 10 个 PowerShell 模块、从自绘输入栏到真实 WPF TextBox 的演进；
3. **码主作为"码主"提出的改进想法**——包括被否决的设计与纠偏案例；
4. **可实际运行演示**——一键无界面演示脚本 `scripts/demo.ps1`、实测记录 `docs/demo-transcript.txt` 与桌面交互演示清单。

| 项目名片 | |
| --- | --- |
| 名称 / 版本 | TerCmd 0.1.0（WPF · .NET 10 · Windows） |
| 仓库 | <https://github.com/tertledove39/TerCmd> |
| 源码规模 | C# 40 个文件约 8,700 行；XAML 2 个；PowerShell 模块 10 个、10 个 `.psm1` 约 3,100 行 |
| 内置命令 | 10 个 PowerShell 模块、51 个公开函数（另有 `TerCmd.Common` 7 个内部辅助函数）；`help` 目录/别名条目 92 条 |
| 外部工具 | 通过 winget 安装约 15 个（ImageMagick、FFmpeg、ExifTool、oxipng、Pandoc、pdfcpu、qpdf、7-Zip、ripgrep、fd、jq、Miller、yt-dlp、aria2、Vim） |
| 安装版 | `%LOCALAPPDATA%\Programs\TerCmd`（约 64.6 MB，桌面快捷方式"TerCmd 唤出"） |
| 提交记录 | `541bc37`（初版源码，12-20）、`77695f7`（批处理/多任务/输入法重构，12-27）、`f93155a`（find 提速，12-28）、`8452fa6`（编辑体验，12-28）、`330d26e`（清理/忽略规则，12-28）及本报告提交 |

---

## 1. 与 AI 的主要交流信息

### 1.1 协作方式

整个开发采用一种紧凑的**"对话驱动 + 实机验证 + 小步提交"**闭环：

```
码主：一个短句需求 / 一个现象 / 一张截图 / 一次吐槽
  → AI：读代码、查日志、复现问题（必要时计时/抓 IL/跑无界面进程）
  → AI：改代码 → dotnet build → 实测（headless 或安装版 Medium 进程）→ 更新 help/README/DESIGN
  → AI：简要说明"根因 + 改了什么 + 怎么验证 + 当前状态"
  → 码主：继续用，发现下一个问题或提出新想法
```

交流特点：

- **码主的输入多为口语化短句**（"启动不了啊""没法输入中文了""反复卡死""操作台马粪了"），很少指定实现细节，只提"要什么效果 / 现在哪里不对"；
- **AI 的回复遵循固定结构**：先给原因或结论，再列改动点（带文件链接），给可复制命令，最后说明部署与验证状态；
- **每轮都有可核对的证据**：构建结果、无界面运行输出、`shell.log` 日志行、归档文件、`git commit` 哈希；
- **码主会直接否决不符合直觉的设计**（顶部常驻信息条、`edit -C` 流程、`open` 目录弹资源管理器），这正是设计被"码主"持续打磨的方式。

### 1.2 主要交流时间线

> 表中"码主指令"为原话节选（完整原文见附录 A）。

| 阶段 | 码主指令（节选） | AI 的关键动作与产出 |
| --- | --- | --- |
| 初始设计 | 设计 WPF .NET 10 增强命令行：全屏半透明、双击 `~` 显示、`Esc` 隐藏、独立后端、兼容 PowerShell、`ai(prompt, outputType)` 返回强类型对象；先说明设计再实现 | 给出并确认架构：Shell（WPF）+ Host（PowerShell 7.6.10 SDK）双进程、命名管道 JSON-RPC、自定义字符网格终端、AI 兼容 OpenAI 协议且默认离线 mock |
| 确认实现 | "继续" | 按推荐默认值实现初版：双进程 + 命名管道、自绘网格终端（ANSI 着色、宽字符、表格、选区、滚动）、对象渲染器、AI 强类型与 JSON Schema、配置与深色半透明主题 |
| 常驻后台 | "我希望的是shell不会自动关闭 默认挂起在后台 我按··就立刻显示出来 按esc就隐藏" | 后台常驻态（透明 + 不可点击 + 不可激活）、`ShowOverlay/HideOverlay`、Foreground 强制激活、单实例二次启动唤出信号 |
| 启动与唤出 | "启动不了啊" | 手动启动即显示覆盖层、备用全局热键 `Ctrl+Alt+Space`、托盘、桌面快捷方式脚本 `scripts\install-shortcut.ps1`、启动失败提示 |
| 帮助系统 | "输入help时 给出常见命令 别名及其解析" | `Get-TerCmdHelp` 增强：命令目录、别名/自建函数/Frontend 命令的帮助、参数详情、示例 |
| 清屏与存档 | "允许使用clr命令清空终端输出…" → 码主纠正："嗯我不是要这样的 我只是希望每次清空之后都会显示 TerCmd `<版本>` `<终端编号>` `<时间戳>` 新增一个历史记录存档功能" | 否决"顶部常驻信息条"；`ClearOp` 清屏后打印一行身份横幅；`ShellArchive` 记录每次会话（命令、输出、清屏标记） |
| 软件目录 / 搜索 / 多任务 | "不要写入appdata 存入软件目录就可以了 请加入Lertaro的搜索兼容 允许打开多个不同的界面 如task1 task2 task3 … task-list … task-x … 任务就相当于不同的标签页" | 存档迁到软件目录 `archive\`；Lertaro 语法子集 `find`；多任务 `TaskView` 与 `task<N>/task-list/task-close` 前端命令、按任务保持会话 |
| 打开搜索结果 | "find之后 我要怎么打开搜出来的文件呢？" | `find -Open/-Reveal/-Index`；管道 `open` / `reveal` 写法；`pick`、结果表 `序号` 列、隐藏 `PSPath`、最近结果缓存（`open 1`）；目录"打开" = 进入目录 |
| 10 分钟增强 | "最快见效（10 分钟）：初始化 UTF-8、`tools\` 加入 PATH、`reload-path` 与 `tools` 探测；建立批处理模块（file-rename / file-organize / file-dedup / img-resize / img-convert，预览 + 不覆盖）；后续加进度回调与 ai 计划确认" → "补完" | 会话初始化 UTF-8；PATH 从注册表刷新并前置 tools；`tools` 24 工具探测、`reload-path`；新建 `TerCmd.Batch`（默认预览 + `-Apply`）；模块自动加载；help/README/DESIGN 更新。计划中的"进度回调 / ai 计划确认"留作后续 |
| 帮助与选区 | "更新help"；"为什么选择文字会导致文字往旁边轻微挪动？" | help 全面细化；修复选区渲染：选区只画背景层，字形布局与选区无关；宽字符逐列标记、精确 advance、不再按选区切片重排 |
| 工具生态 | Gemini 提供的工具清单 + "这是gemini帮我提出的可能有用的功能 请你帮我也把这些功能加入支持" | 新增 `TerCmd.Common/Media/Photo/Doc/Data/Net/Search` 7 个模块、约 31 条命令（媒体/图片/EXIF/PDF/文档/数据/下载/搜索）；winget 批量装工具；修一串真实缺陷（尺寸 `[byte]` 位移位、crop 平铺、webm 编码、pdfcpu `--upw`、`LASTEXITCODE`、Miller 换行、aria2c 刷屏等） |
| 打开文件夹失败 | "错误: The variable '$([char]27)' cannot be retrieved … 拒绝访问"（打开 `Ch10` 文件夹）；后续截图显示 `explorer.exe` 0xc0000142 | 目录"打开"改 `Set-Location`；新增 `Open-TerCmdPath` cmdlet：目录=进入目录、文件=STA 线程 `ShellExecute`、定位=`SHOpenFolderAndSelectItems` 失败则进父目录 |
| Alt+Tab 卡住 | "在这个界面使用Alt+Tab会导致程序失去焦点 但也无法切换程序" | 新增 `hideOnFocusLost`（默认 true）：失焦后延迟 ~120ms 轮询，确认前台是真实应用才隐藏；忽略输入法 / 系统浮层窗口 |
| 权限等级不一致 | "还是无法打开文件 word 其他文件都不行 比如pdf会提示权限等级不一致 以及fd要怎么用？能不能help写的易用一些" | 定位根因：从沙箱/工作区启动的进程被降到 **Low 完整性（0x1000）**，无法 `ShellExecute` 关联程序（Word/PDF/记事本），`explorer.exe` 直接 0xc0000142；给出解决方案：安装到 `%LOCALAPPDATA%\Programs\TerCmd` 以 **Medium（0x2000）** 启动，启动/open 时检测并告警；`help fd`/搜索帮助改写，`file-search/text-search` 默认字面量匹配、`-Regex` 才正则 |
| 中文输入（第一次） | "没法输入中文了" | 先做失焦守卫忽略 IME/系统窗口、`Key.ImeProcessed` 提前返回、`TextInputStart/Update` 时 `ImmSetCompositionWindow` 定位组合窗——仍未根治 |
| 中文输入（根因） | "不能把vim啥的接入吗 以及为什么又没法输入中文了 这到底是什么原因？" | 承认上一版只是治标：**自绘输入栏不是真正的文本控件**，系统输入法无法建立 TSF 组合流程。把 `TerminalControl` 改为 `Grid`，输入行换成真正的 WPF `TextBox` 子控件（原生候选窗/内联组合/选区/粘贴/撤销）；终端快捷键只在 `PreviewKeyDown` 拦截，组合态按键（`Key.ImeProcessed`）透传。实测码主输入 `file-search 程序设计` 成功进入归档 |
| vim 等交互程序 | 同上（"不能把vim啥的接入吗"） | 说明行式缓冲区不支持全屏 TUI；新增 `term <命令> [参数...]` 用 Windows Terminal（`wt -d <cwd> <exe> <args>`）在新窗口运行 vim/nvim/less/python/ssh；安装 Vim 9.2 并加入用户 PATH；`vi/nvim/gvim/notepad` 包装器；文档同步 |
| 重命名 | "怎么重命名" | 指引 `ren`/`rni`（Rename-Item）、`mv`、`file-rename` 批量；help 速查与 README 补充 `ren / rni` 条目与示例 |
| 推送 | "推送" | 提交 `77695f7` 并 push 到 `origin/master` |
| 反复卡死 | "反复卡死" | 排查进程/日志/归档/耗时：`find` 在用户主目录递归扫到 6 万项上限、耗时约 8 秒且不响应 Ctrl+C；`fd C++` 作为正则输出 2,800+ 行。修复：`find` 默认跳过 AppData/Windows/Program Files/node_modules/.git/.vs/.vscode/bin/obj/packages/Tencent Files 等大目录（`-All` 可含）、`StopProcessing` 支持 Ctrl+C；主目录 `find` 实测 **8s → 0.27~0.31s**；`*.ext` 写法等价 `:.ext` 扩展名过滤；help/README 说明 |
| 编辑体验 | "这个每次都得read edit -C来编辑是不是有点小众变态了 操作台马粪了" | 承认 `-C/-NoOpen` 只应是脚本/管道接口；新增 `vim/vi/nvim/notepad/gvim` 直通命令（vim 走新终端窗口、GUI 编辑器不阻塞），`edit` 默认打开默认编辑器并支持 `$env:TERCMD_EDITOR`；help「编辑」分组与 README 重写为自然流程 |
| 本报告 | "报告中记录AI实现整个软件系统全过程：1）主要与AI交流信息 2）设计的不断完善过程 3）个人作为"码主"对AI完成过程提出各种改进想法 4）可以实际运行演示" | 编写本报告；新增一键演示脚本 `scripts/demo.ps1` 与实测记录 `docs/demo-transcript.txt`；生成 Word 版报告 |

### 1.3 交流中的典型问答模式

- **"现象 → 根因 → 修复 → 验证"**：码主通常只给现象（打不开文件、中文打不了、卡死、选中文字挪位），AI 负责复现和定性。例如"打不开文件"最终定位到的是**进程完整性级别**而非代码逻辑；"卡死"最终定位到的是 **find 全目录扫描 + 不可取消**而非界面死锁；"中文打不了"最终定位到的是**自定义绘制输入栏没有真正的文本输入控件**。
- **用数据说话**：`find` 提速前后用进程内计时对比（8s → 0.3s）；扫描条目从 60,000 上限降到约 7,000；`file-search` 与 `find` 的耗时差异；构建 0 警告 0 错误。
- **不掩饰局限**：当码主问"为什么又不能输中文"，AI 明确说明上一轮只是治标，并给出根因与根治方案；当码主质疑 `edit -C`，AI 直接承认设计不合理并改为符合直觉的方案。

---

## 2. 设计的不断完善过程

### 2.1 最终架构

```
┌────────────────────────── TerCmd.Shell.exe（WPF 前端）──────────────────────────┐
│ OverlayWindow   透明全屏覆盖层：亚克力背景、常驻/显示/隐藏、失焦自动隐藏(120ms 守卫) │
│                 全局热键（双击 ~ / Ctrl+Alt+Space）、托盘、单实例二次启动唤出信号       │
│ TerminalControl (Grid)  输出区：自绘字符网格（ANSI 颜色、宽字符、表格、选区、滚动）    │
│                        输入区：真正的 WPF TextBox 子控件（原生 IME / 选区 / 粘贴 / 撤销）│
│ App             TaskView 多任务标签页、历史、ShellArchive、Tab 补全合并前端命令        │
└───────────────────┬──────────────────────────────────────────────────────────────┘
                    │ 命名管道 NDJSON JSON-RPC（HostClient ↔ RpcConnection）
                    │ hello / execute / cancel / complete / ui.resize / session.reset
                    │ 通知：exec.render / exec.state / exec.prompt / ai.delta / host.log…
┌───────────────────▼──────────────────────── TerCmd.Host.exe（PowerShell 后端）─────────────────┐
│ SessionManager   每个任务一个 PwshSession（独立 Runspace，可并行）                             │
│ PwshSession      PSHost、会话初始化（UTF-8、PATH、模块自动加载）、TabExpansion2 补全          │
│ ObjectRenderer   PowerShell 对象 → RenderOp（Text/Table/Clear/Notice）                         │
│ 自定义 Cmdlet     Invoke-Ai / Get-TerCmdHelp / Clear-TerCmd / Find-TerCmdItem / Open-TerCmdPath / Open-Lertaro │
│ PowerShell 模块   Batch / Media / Photo / Doc / Data / Net / Search / Text / Session / Common   │
│ AI               IChatModel（OpenAI 兼容 SSE / 离线 mock）+ Schema 生成/校验/修复重试           │
└────────────────────────────────────────────────────────────────────────────────────────────────┘
```

### 2.2 迭代阶段与设计变化

| 阶段 | 设计变化 | 驱动 |
| --- | --- | --- |
| M0 骨架 | 双进程（WPF Shell + PowerShell Host）+ 命名管道 JSON-RPC；自定义字符网格终端；`RenderOp` 渲染协议；AI 强类型对象（JSON Schema 校验 + 重试 + mock）；深色半透明主题与配置 | 初始需求 |
| M1 常驻唤出 | 后台常驻态（透明 + 不可点击 + 不可激活）；`ShowOverlay/HideOverlay`；备用热键；托盘；桌面快捷方式；单实例信号唤出 | "默认挂起在后台，按··立刻显示，按 esc 隐藏" |
| M2 终端体验 | 字符网格渲染（SGR 颜色、宽字符、表格、选区复制、滚动回看）；选区渲染修复（背景/字形两遍、宽字符钉列、精确 advance）；历史与光标 | 实际使用 + "选中文字会往旁边挪" |
| M3 帮助/清屏/存档 | `help` 目录与别名解析、命令详情；清屏后一行身份横幅；`ShellArchive` 历史存档；存档从 AppData 迁到软件目录 | "输入 help 给常见命令及解析""clr 后显示版本/终端编号/时间戳，新增历史存档""不要写入 appdata" |
| M4 多任务与搜索 | 每任务独立会话与终端；`task1/task2/task-list/task-x`；Lertaro 语法子集 `find`（模糊/精确/前缀/后缀/排除/或/分类/扩展名/排序/盘符）；结果序号、`PSPath`、缓存；`open/reveal/pick` | "允许多任务标签页，加入 Lertaro 搜索兼容""find 后怎么打开文件" |
| M5 模块化扩充 | `tools\` 加入 PATH 并从注册表刷新；`tools` 工具探测、`reload-path`；`TerCmd.Batch`；后续 7 个工具模块；模块自动加载（按目录排序导入）；UTF-8 会话初始化；默认预览 + `-Apply` 约定 | "10 分钟见效"计划、"补完"、Gemini 工具清单 |
| M6 打开/定位/焦点 | `Open-TerCmdPath`：目录→`Set-Location`、文件→STA `ShellExecute`、定位→`SHOpenFolderAndSelectItems`；`hideOnFocusLost` 自动隐藏 + IME/系统浮层白名单；Low IL 检测提示与 Medium 安装版 | 文件夹打开拒绝访问、`explorer.exe` 0xc0000142、Alt+Tab 切不走、权限等级不一致 |
| M7 输入法根治 | `TerminalControl` 由 `FrameworkElement` 改为 `Grid`，输入栏改为真正的 WPF `TextBox`（透明背景 / 无边框 / 终端字体），由 WPF/TSF 原生处理组合、候选窗、选择、粘贴、撤销；终端快捷键集中在 `PreviewKeyDown`；补全/历史/提交逻辑迁移到 TextBox | "没法输入中文了""又没法输入中文了 到底是什么原因" |
| M8 输入与编辑体验 | `term`（Windows Terminal 新窗口运行 TUI）；Vim 安装与 `vim/vi/nvim` 包装器；`gvim/notepad` 非阻塞直通；`read/edit` 文本模块与 `-Content/-Template/-NoOpen`；`TERCMD_EDITOR`；`ren/rni` 文档 | "不能把 vim 接入吗""怎么重命名""edit -C 小众变态" |
| M9 性能与取消 | `find` 默认跳过常见大目录、`-All` 包含、`StopProcessing` 支持 Ctrl+C、`*.ext` 等价扩展名过滤；Tab 补全走 `session.complete` RPC | "反复卡死" |

### 2.3 关键设计决策与取舍

| 决策 | 理由 | 代价 / 后续 |
| --- | --- | --- |
| 双进程：WPF Shell + 独立 Host，命名管道 JSON-RPC | UI 与 PowerShell 运行时隔离；Host 崩溃不影响前端并可重启；按任务多会话可并行 | 需要协议与消息序列化；对象渲染、交互提示、补全都得走 RPC |
| 托管 PowerShell SDK（7.6.10）而非手写解析 | 原生 PowerShell 语义、对象管道、模块/函数/变量/别名、AI 输出对象可直接进管道 | Host 启动较重（约 3~5 秒）；复杂 Format-* 渲染需自定义 ObjectRenderer 兜底 |
| 输出区自绘字符网格（而非直接嵌入终端控件） | 完全掌控半透明主题、表格排版、选区、CJK 宽字符、滚动与性能 | 不是全屏 VT100 模拟器：vim/less/htop 等 TUI 不能内嵌 → 用 `term` 外开；输入法需单独处理 → 最终用 TextBox 输入栏解决 |
| 批处理命令用 PowerShell 模块而非 C# cmdlet | 改脚本快速迭代、无需反复编译；模块随 Host 目录复制即可 | 外部工具依赖较多，需要 `tools` 探测与安装提示 |
| 批处理默认"预览表格"，`-Apply` 才执行 | 文件重命名/压缩/转换等批量操作有破坏性，默认预览更安全 | 用户需要多打一个 `-Apply`；输出写到独立目录、不覆盖原文件 |
| 存档放软件目录 `archive\`，仅配置在 AppData | 码主明确要求"不要写入 appdata，存入软件目录"；安装版目录 `%LOCALAPPDATA%\Programs\TerCmd` | 安装版可写性需要注意；已实现按软件目录定位 archive |
| 打开目录 = 进入目录（cd），不是启动资源管理器 | 受限/沙箱环境下 explorer 常失败（0xc0000142/拒绝访问）；在终端里进目录更顺手 | 定位到文件夹时用 `reveal` 或 Shell API，不可用则进入父目录并告警 |
| `hideOnFocusLost` 默认开启 + 120ms 守卫 | 全屏置顶会挡住 Alt+Tab 切换；失焦即隐藏让用户能切走 | 必须忽略输入法/系统浮层窗口，否则会误隐藏（曾导致"中文输入时窗口消失"） |
| 输入栏使用真实 WPF TextBox 子控件 | 原生 TSF 中文输入法、候选窗跟随光标、内联组合、选区、粘贴、撤销；这是唯一根治方案 | 重写输入、补全、历史、按键处理；`TerminalControl` 从 FrameworkElement 变为 Grid |
| `find` 默认跳过常见大目录，`-All` 才全扫 | 主目录全量扫描命中 6 万上限、约 8 秒且不可取消；跳过 AppData/.vscode/bin/obj 后约 0.3 秒 | 默认搜不到被跳过的目录，需 `-All`；帮助与 README 已明确说明 |
| 交互式 TUI 交给系统终端窗口（`term`） | 在不实现完整终端模拟器的前提下立刻可用；支持 vim/nvim/less/python/ssh 等一切控制台程序 | 不是同一窗口；窗口焦点切换会触发覆盖层自动隐藏（符合设计） |
| 编辑器直通命令（vim/gvim/notepad/code） | 符合命令行用户直觉："想用什么编辑器就敲什么"；GUI 编辑器不阻塞终端 | 依赖用户已装相应编辑器；缺失时给 winget 安装提示 |

### 2.4 被码主否决或纠正的设计

| 最初设计 | 码主的反馈 | 修正后的设计 |
| --- | --- | --- |
| 清屏后在终端顶部常驻显示终端信息 | "嗯我不是要这样的 我只是希望每次清空之后都会显示 TerCmd <版本> <终端编号> <时间戳>，新增历史记录存档" | 清屏仅打印一行横幅，历史由 `ShellArchive` 完整保存 |
| 历史/存档写入 AppData | "不要写入 appdata 存入软件目录就可以了" | 存档迁到软件目录 `archive\` |
| 打开目录调用 `explorer.exe` | 打开文件夹报"拒绝访问"、`explorer.exe` 0xc0000142 | `open` 目录=进入目录；文件用 ShellExecute；定位用 Shell API 并回退进入父目录 |
| 自绘输入栏上做 IME 组合窗定位 | "没法输入中文了""又没法输入中文了" | 输入栏换成真实 WPF TextBox，IME 交给 WPF/TSF |
| `edit` 以 `-Content / -NoOpen` 为主推用法 | "每次都得 read edit -C 来编辑是不是有点小众变态了" | `edit <文件>` 默认打开编辑器；`vim/gvim/notepad/code` 直通；`-Content/-NoOpen` 只留给脚本与管道 |
| `find` 全目录扫描 | "反复卡死" | 默认跳过常见大目录（`-All` 包含）、支持 Ctrl+C 取消、`*.ext` 自动等价于扩展名过滤 |

---

## 3. 码主（用户）的改进想法与落地

### 3.1 "码主"的角色

这个项目中，码主不是写代码的人，而是**产品负责人 + 验收人 + 真实用户**，其贡献体现在四类动作：

1. **定方向与优先级**：常驻后台、默认不写 AppData、多任务标签页、Lertaro 搜索兼容、默认预览不覆盖、"10 分钟见效"的排序；
2. **持续验收与找茬**：用真实桌面环境每天使用，发现选中文字位移、文件夹打不开、Word/PDF 权限等级不一致、Alt+Tab 切不走、中文输入失效、卡死、edit 体验差等真实问题；
3. **引入外部能力**：把 Gemini 整理的工具清单交给 AI 落地为 31 条命令；
4. **直接否决与纠偏**：否掉顶部常驻信息条，批评 `edit -C` 流程"小众变态"，要求"帮助写得易用一些"。

AI 负责把这些意图转成可运行、可验证、可维护的实现，并在每轮给出验证方式。**"码主定目标和验收标准，AI 负责实现与举证"** 是这次能持续演进的关键。

### 3.2 码主改进想法 → 落地 → 验收对照

| 码主提出的想法 / 问题 | 需求或根因 | 最终落地 | 验收证据 |
| --- | --- | --- | --- |
| 默认挂起后台，`··` 唤出，`Esc` 隐藏 | 不想看到一个常驻窗口 | 后台常驻态 + 热键 + 托盘 + 快捷方式；显示/隐藏保留会话 | `shell.log` 中 `overlay shown / hidden` 记录、手工验证 |
| "启动不了啊" | 启动后没有可见反馈 / 唤出失败 | 手动启动即显示；备用热键；单实例唤出信号；托盘与快捷方式 | 安装版重启日志、桌面快捷方式 |
| `help` 给常见命令、别名及解析 | help 太简略 | `help` 总览分组 + `help <cmd>` 详情 + 别名/函数/frontend 命令解析 + 外部工具分组 | `docs/screenshot-help.png`、`help` 无界面输出 |
| 清屏后显示身份横幅 + 历史存档（否掉顶部常驻条） | 既要识别信息又不要遮挡 | `ClearOp` 单行横幅；`archive` 按终端/时间保存完整历史 | `docs/screenshot-clear-banner.png`、`archive\*.log` |
| 存档不要 AppData，放软件目录 | 便携 / 用户要求 | archive 迁到软件目录；安装版固定目录 | 安装版 `archive\T1-*.log` |
| Lertaro 搜索兼容 | 习惯的快速搜索语法 | `find` 支持模糊/精确/前缀/后缀/排除/或/分类/扩展名/排序/盘符/`*.ext` 扩展名便利写法；`-Path/-Depth/-First/-Files/-Folders/-All` | 实测主目录 `find C++`、`find *.md`；帮助文档 |
| 多任务标签页 | 同时开多个终端 | `TaskView` + `task1/task2/task-list/task-close/task-x`；每任务独立 Runspace 与终端 | `docs/screenshot-tasks.png`、`task-list` 输出 |
| `find` 后怎么打开结果 | 找到后无从下手 | `find -Open/-Reveal/-Index`；管道 `open` / `reveal`；`pick`、序号列、缓存、`open 1` | 无界面与安装版实测；help/README |
| 10 分钟增强 + "补完" | 会话环境与批处理基础能力 | UTF-8 初始化、tools PATH 前置与注册表刷新、`tools` 探测、`reload-path`、`TerCmd.Batch`（15 命令）、模块自动加载 | demo 输出（模块列表、批处理预览/执行） |
| 更新 help / 选中文字位移 | 文档与渲染缺陷 | help 重写；选区渲染改为背景层与字形层分离、宽字符逐列、精确 advance | 选中文本不再偏移；`docs/DESIGN.md` 第 3 节记录 |
| 接入 Gemini 工具清单 | 希望覆盖媒体/图片/文档/数据/下载/搜索 | 7 个模块 31 条命令；winget 安装工具；统一预览 + `-Apply`；缺工具提示 | demo 输出 `img-info`/`img-resize`/`doc-convert`/`data-filter`；各模块帮助 |
| 打不开文件 / `权限等级不一致` / explorer 0xc0000142 | 沙箱下工作区 exe 被降为 Low IL | 安装版 Medium 运行；`Open-TerCmdPath`（STA ShellExecute / Shell API）；Low IL 启动告警与提示；目录打开=cd | 完整性级别探测（0x1000 vs 0x2000）、安装版打开 txt/pdf/docx 成功、告警输出 |
| Alt+Tab 切不走 | 全屏置顶挡住切换 | `hideOnFocusLost=true`：失焦延迟 120ms 确认前台是真实应用才隐藏；忽略 IME/系统浮层 | `shell.log` 中 `overlay entered background (resident)` 与焦点恢复；实际切换验证 |
| `fd` 怎么用、help 易用些 | 帮助按命令罗列、外部工具门槛高 | `help fd`/`help rg`/工具分组与示例；`file-search/text-search` 默认字面量、`-Regex` 才正则；帮助按"做事"组织 | `help file-search`、demo 输出 |
| 中文输入不了（两次反馈） | 自绘输入栏不是文本控件，无 TSF 组合 | 输入栏换真实 WPF TextBox；快捷键只在 PreviewKeyDown；Code 根因说明 | 码主实际输入中文 `file-search 程序设计` 出现在归档；本报告演示中 `read` 输出中文正常 |
| 接入 vim 等交互程序 | 行式终端不支持全屏 TUI | `term` 用 Windows Terminal 新窗口运行；安装 Vim并加 PATH；`vim/vi/nvim/gvim/notepad` 直通命令 | `vim` 命令验证、`term` 实测生成文件；`help vim`/`help term` |
| 怎么重命名 | 没有明显入口 | `ren`/`rni`（Rename-Item）、`mv`、`file-rename` 批量（预览 + `-Apply`）；help/README 补充 | 无界面实测单个/批量重命名；demo 输出预览→执行 |
| "反复卡死" | find 全目录扫描 8s 且不可取消；fd 原始正则输出过大 | `find` 默认跳过常见大目录（AppData/Windows/node_modules/.git/bin/obj 等 27 类）、`-All`、Ctrl+C 取消；帮助建议用 `file-search`；`*.ext` 语法 | 进程内计时 8s→0.27~0.31s；扫描 7000 项；demo 输出 |
| `edit -C` 太小众 | 交互不直觉 | `edit <文件>` 默认编辑器；`TERCMD_EDITOR`；`vim/gvim/notepad/code` 直通；help 重组 | `help edit` 新文案；编辑器包装器实测（`vim`/`notepad`/`gvim` 解析） |

### 3.3 典型案例复盘

**案例一：清屏设计被否决（"不要顶部常驻信息栏"）**
- 最初理解：终端顶部常驻显示 TerCmd 版本、终端编号、时间。
- 码主纠正：只在**每次清空之后**打印一行身份信息，并**新增历史记录存档功能**。
- 落地：`ClearOp` → 写入单行 ANSI 横幅；`ShellArchive` 记录会话头、每条命令与输出、清屏标记；后续按码主要求把存档从 AppData 迁到软件目录。
- 结果：设计从"占用屏幕空间的状态栏"变为"不打扰 + 可追溯"，成为后续 `archive` 查看功能的基座。

**案例二：从"打不开文件"到 Low 完整性根因**
- 现象链：打开文件夹报拒绝访问 → `explorer.exe` 0xc0000142 → 打开 Word/PDF 提示"权限等级不一致"。
- 排查：对比"工作区内启动的 exe"与"系统目录 exe"的进程完整性级别，发现 DSH 沙箱会把工作区可执行文件以 **Low（0x1000）** 启动；Low IL 无法通过 `ShellExecute` 调用关联程序（AppX 记事本、Word 等）并把资源管理器启动失败包装成 0xc0000142。安装到 `%LOCALAPPDATA%\Programs\TerCmd` 后以 **Medium（0x2000）** 运行，问题消失。
- 落地：`TerCmdShell.IsLowIntegrity()` 启动告警 + 打开失败提示"请从桌面快捷方式正常启动 TerCmd"；`open` 目录=进入目录；文件用 STA 线程 ShellExecute；`reveal` 用 Shell API，失败进父目录并警告。这是"环境也是产品问题"的典型案例。

**案例三：中文输入"又"坏了 → 输入栏重构**
- 第一轮修复（治标）：失焦守卫忽略 IME/系统窗口、`Key.ImeProcessed` 提前返回、`TextInputStart/Update` 时用 `ImmSetCompositionWindow` 定位组合窗，仍无法稳定工作。
- 码主追问："又没法输入中文了 这到底是什么原因？"
- 根因：`TerminalControl` 是自绘控件，只维护 `_input` 字符串与自定义光标，没有真正的文本编辑控件，也没有 TSF 文本存储，输入法无法正常组合；之前只处理"窗口隐藏"并未解决"输入"本身。
- 根治：`TerminalControl` 继承 `Grid`，底部放真实 WPF `TextBox`（透明背景/无边框/终端字体/主题色）；IME 交给 WPF/TSF；终端快捷键仅拦截 回车/Esc/Tab/↑↓/PageUp/PageDown/Ctrl+C/V/L/Shift+Insert；组合态按键放行。码主随后成功输入 `file-search 程序设计`。

**案例四：`edit -C` 被批"小众变态" → 回归直觉**
- 问题：帮助把 `edit md -Content "..." -NoOpen` 放在主推位置，而真实命令行用户期待的是 `vim file.md`、`notepad file.txt`、`code file.md`。
- 落地：`edit <文件>` 默认打开默认关联编辑器；`vim/vi/nvim` 自动在独立终端窗口打开 Vim；`gvim/notepad` 异步启动不阻塞；`code` 用 VS Code CLI；`$env:TERCMD_EDITOR` 可覆盖 `edit` 的编辑器；`-Content/-NoOpen/-Template` 仅保留在"脚本/管道"场景；help 按"日常编辑 / 脚本写入"重排。这是一次**AI 从开发者视角切换回用户视角**的修正。

### 3.4 验收证据一览

| 能力 | 验收方式 | 证据 / 状态 |
| --- | --- | --- |
| 常驻 / 唤出 / 隐藏 / 会话保持 | 桌面实际操作 + 日志 | `shell.log`：`TerCmd started resident (hidden)`、`overlay shown`、`overlay entered background (resident)` |
| 帮助系统 | 桌面 + 无界面 | `docs/screenshot-help.png`、demo 输出 |
| 清屏横幅 + 历史存档 | 桌面 + 文件 | `docs/screenshot-clear-banner.png`、安装版 `archive\T1-*.log` |
| 多任务标签页 | 桌面 | `docs/screenshot-tasks.png` |
| AI 强类型对象 | 桌面 + 无界面 demo | `docs/screenshot-ai-typed.png`、demo 第 8 节（`Score` 为 `Int64`） |
| 终端渲染 / 命令 / 表格 | 桌面 + 截图 | `docs/screenshot-command.png` |
| 内置模块与批处理 | 无界面 demo | `docs/demo-transcript.txt`：`file-rename` 预览/执行、`img-info`、`img-resize`、`doc-convert`、`data-filter` |
| 搜索 | 无界面 demo + 计时 | demo 第 4 节；`find` 主目录 0.27~0.31s |
| Tab 补全 | 无界面 demo（TabExpansion2） | `Get-Chi → Get-ChildItem`、`img-re → img-removebg / img-resize`、`edit wel → .\welcome.md` |
| 编辑器 / vim / term | 命令验证 + 实际使用 | `vim`/`gvim`/`notepad`/`nvim` 函数解析；`term` 新窗口生成文件；`help vim` |
| 中文输入法 | 码主实际使用 | 归档命令 `file-search 程序设计`；TextBox 重构后 `read`/`edit` 中文正常 |
| 打开文件 / 定位 | 安装版 Medium + 无界面 | 任务书 txt/pdf/docx 打开成功；`reveal` 回退策略；Low IL 告警输出 |
| 代码交付 | 提交记录 | `77695f7`、`f93155a`、`8452fa6`、`330d26e` 等已推送到 GitHub |

---

## 4. 可实际运行演示

### 4.1 环境与构建

**环境**：Windows 11 x64、.NET 10 SDK（`net10.0-windows`）、PowerShell 7.6.10（由 `Microsoft.PowerShell.SDK` 提供，无需全局安装 PowerShell 7，但建议安装）、后续批处理功能可选装外部工具。

```powershell
git clone https://github.com/tertledove39/TerCmd.git
cd TerCmd
dotnet build TerCmd.slnx                      # 构建
.\scripts\run.ps1                             # 构建并启动开发版桌面覆盖层
.\scripts\install-shortcut.ps1                # 在桌面创建「TerCmd 唤出」快捷方式（优先使用安装版）
.\scripts\demo.ps1                            # 一键无界面演示，记录写入 docs\demo-transcript.txt
```

**安装版**（推荐日常使用，避免工作区沙箱把进程降为 Low 完整性）：`%LOCALAPPDATA%\Programs\TerCmd\TerCmd.Shell.exe`，桌面快捷方式"TerCmd 唤出"。从桌面快捷方式或资源管理器正常启动后，进程为 Medium 完整性，打开文件 / 调用系统程序才不会被拒绝。

**外部工具**（可选，缺了 `tools` 会提示）：ImageMagick (`magick`)、FFmpeg/ffprobe、ExifTool、oxipng、Pandoc、pdfcpu、qpdf、7-Zip、ripgrep (`rg`)、fd、jq、Miller (`mlr`)、yt-dlp、aria2c、Vim。可 `winget install` 安装后在终端中执行 `reload-path` 刷新 PATH。

### 4.2 一键无界面演示（已实测）

脚本 `scripts/demo.ps1` 会启动真实的 `TerCmd.Host.exe` 进程，在临时工作目录里按顺序演示 9 个方面：会话环境与模块、help、`read/edit`（Markdown 中文渲染）、`file-search/text-search/find`、Tab 补全（`TabExpansion2`）、批处理预览与 `-Apply`（`file-rename`、`img-resize`）、`doc-convert`（Pandoc）、`ai` 强类型对象、`data-filter`（Miller）。**默认只写临时目录，不碰真实文件**；从安装版 Host 启动时进程为 Medium，不出现低完整性告警。

实际运行记录（2026-12-31 21:40:56，完整版见 `docs/demo-transcript.txt`）：

```text
== 1. 会话环境 ==
PowerShell: 7.6.10
内置模块: Batch, Common, Data, Doc, Media, Net, Photo, Search, Session, Text
外部工具: magick/ffmpeg/exiftool/pandoc/pdfcpu/rg/fd/jq/mlr/7z/vim 中已找到 11 个

== 2. 帮助系统 ==
TerCmd 帮助
  · 直接输入命令，Enter 执行；Tab / Shift+Tab 自动补全（命令、路径、参数、变量）
  · ESC 隐藏到后台；双击 ~ 或 Ctrl+Alt+Space 唤出；clr 清屏；archive 看历史存档
  · 想看某个命令怎么用：help <命令>  例如 help open / help find / help file-search / help img-resize

== 3. 读取 / 创建 Markdown 与文本（read / edit） ==
已创建并写入：…\welcome.md（UTF-8，4 行）
■ TerCmd 演示
  • 在终端里阅读 Markdown
  • 用 read 查看，用 vim / edit 编辑
已创建并写入：…\notes.txt（UTF-8，2 行）
第一行
第二行

== 4. 搜索：file-search (fd) / text-search (rg) / find (Lertaro 语法) ==
序号  名称          类型  大小  修改时间
1   welcome.md  文件  99 B  2026-12-31 21:40
已缓存 1 项：可直接 open <序号> / reveal <序号> / pick <序号>

== 5. Tab 补全（与输入栏 Tab 相同的 TabExpansion2 引擎） ==
  Get-Chi<Tab>  ->  Get-ChildItem
  img-re<Tab>  ->  img-removebg / img-resize
  edit wel<Tab>  ->  .\welcome.md

== 6. 批处理：默认只预览，加 -Apply 才执行（file-rename / img-resize） ==
状态  原名称        新名称             说明
预览  alpha.txt  demo-alpha.txt  未实际修改
预览  beta.txt   demo-beta.txt   未实际修改
执行后: demo-alpha.txt, demo-beta.txt
名称        格式   尺寸     大小     修改时间
demo.png  PNG  64x48  299 B  2026/12/31 21:40
执行后: demo.png

== 7. 文档转换（Pandoc：md -> docx） ==
属性  值          | 状态 成功 | 输出 report.docx | 大小 10.55 KB

== 8. AI 强类型对象（mock 离线模型：返回字段带真实 CLR 类型） ==
Summary  示例文本
Score    42
类型: PSCustomObject  |  Score 的类型: Int64

== 9. 数据（Miller）：过滤 CSV ==
name    apple
amount  120

演示完成
```

要点：`read` 能把 Markdown 渲染为标题 `■` 与列表 `•`；批处理默认只输出"预览"表格，加 `-Apply` 才真正改名/缩放；`ai` 返回的 `Score` 是真正的 `Int64` 而不是字符串；`tab` 补全与终端输入栏使用同一个 `TabExpansion2` 引擎。

### 4.3 桌面交互演示（约 5 分钟）

| 步骤 | 操作 | 预期现象 |
| --- | --- | --- |
| 1 | 启动：双击桌面«TerCmd 唤出»或 `.\scripts\run.ps1`；`Esc`；双击 `~` 或 `Ctrl+Alt+Space` | 半透明全屏覆盖层出现；`Esc` 后收回后台；再次唤出时之前的输出与会话仍在；日志记录 `overlay shown / hidden` |
| 2 | 输入 `help`，回车；`help find`；`help img-resize` | 分组总览与单个命令详解（含示例与参数） |
| 3 | 输入 `Get-Chi` 按 `Tab`；`img-re` 连按 `Tab`/`Shift+Tab`；`edit wel` 按 `Tab` | 命令/子命令/路径候选补全并循环；与 demo 第 5 节一致 |
| 4 | `file-search README`；`find *.md`；`open 1`；`read README.md` | 结果表格 + 序号缓存；`open 1` 打开文件（关联程序）或进入目录；`read` 着色显示 Markdown |
| 5 | `edit README.md`；`vim notes.md`；`notepad notes.txt`；`gvim README.md`；`code README.md` | 默认编辑器 / 新终端窗口中的 Vim / 记事本 / gVim / VS Code 打开文件；GUI 编辑器不阻塞输入栏 |
| 6 | `find *.png -Path <某个目录> -First 3`；`img-resize ... -MaxWidth 1600`；确认后 `-Apply`；`img-info`；`doc-convert docx notes.md`；`data-filter '$amount > 100' sales.csv` | 先预览表格，再执行；输出写入新目录/文件（`_resized`、`_converted` 等） |
| 7 | `Get-ChildItem` 经管道传给 `ai "总结这个目录" -As @{ Summary='string'; FileCount='int' }` | 返回带类型的对象，可直接 `Select-Object`/参与管道（mock 模式返回示例值） |
| 8 | `task2` 新建任务；`task-list` 查看；`task1` 切回；`clr` 清屏；`archive` 查看历史 | 多标签页各自保持会话；`clr` 只打印 TerCmd 版本/终端编号/时间戳横幅；`archive` 列出/查看历史存档 |
| 9 | 中文：在输入栏用微软拼音输入中文（如 `file-search 程序设计`），`Esc` 取消组合 | 候选窗跟随光标、内联组合、回车上屏；组合态按 `Esc` 只取消拼音不隐藏窗口 |
| 10 | `term vim README.md` 或直接 `vim README.md`；在 Vim 中编辑保存后退出；按 `~~` 返回 | Windows Terminal 新窗口运行 Vim，工作目录沿用当前目录；关闭窗口后回到 TerCmd |
| 11 | `exit` 或托盘菜单退出 | 正常退出，History/Archive 已落盘 |

### 4.4 常见问题与排障

| 现象 | 原因 | 处理 |
| --- | --- | --- |
| 提示"检测到 TerCmd 以低完整性级别运行"、打开文件报拒绝访问/权限等级不一致 | 从工作区/受限沙箱启动的进程被降为 Low IL，无法调用关联程序 | 使用安装版 `%LOCALAPPDATA%\Programs\TerCmd\TerCmd.Shell.exe`（桌面快捷方式"TerCmd 唤出"），或从资源管理器正常启动；这是环境限制而非功能故障 |
| 启动后没有出现窗口 | 启动时被判定为后台常驻，或前台窗口抢占了焦点 | 用 `~~` / `Ctrl+Alt+Space` 唤出；查看 `shell.log` 的 `overlay shown` 记录 |
| 输入中文没有候选窗/没反应 | 旧版本自绘输入栏没有 TSF 支持 | 本文所述版本输入栏为真正的 WPF TextBox；请确认运行的是最新构建/安装版（`help` 中的版本与 `shell.log`） |
| `find` 找不到某文件 | 默认跳过 AppData/Windows/Program Files/node_modules/.git/.vs/.vscode/bin/obj/packages/Tencent Files 等大目录 | 加 `-All`；只按文件名找可用更快的 `file-search`；按内容找用 `text-search` |
| `fd C++` 输出几千行 | 原生 `fd` 默认按正则匹配 | 用封装命令 `file-search C++`（默认字面量、表格前 N 条），或 `fd -F C++` |
| `vim`/`term` 打不开 | 未安装 Vim / Windows Terminal 不可用 | `winget install vim.vim`；`term` 会回退到 `Start-Process` 新窗口；用 `tools` 查看已安装工具 |
| 编辑时 `edit x.md` 打开了意想不到的程序 | 跟随系统文件关联（本机 `.md` 关联"花笺"） | 用 `vim x.md` / `code x.md` / `gvim x.md` / `notepad x.md`，或设置 `$env:TERCMD_EDITOR = 'code'` |
| 批处理只显示"预览"没有改文件 | 默认安全策略 | 确认预览表格无误后加 `-Apply` 执行 |
| 缺少 `jpegoptim`/`cwebp`/`Poppler` 等 | 未安装的可选外部工具 | `img-compress` 会自动退回到 ImageMagick；`img-resize` 等可继续用；需要时 `winget` 安装 |

### 4.5 界面截图

![主界面：命令输出与表格渲染](screenshot-command.png)

![help 帮助总览](screenshot-help.png)

![清屏后的身份横幅](screenshot-clear-banner.png)

![多任务标签页](screenshot-tasks.png)

![AI 强类型对象](screenshot-ai-typed.png)

---

## 5. 结果统计与反思

### 5.1 量化统计

| 指标 | 数值 |
| --- | --- |
| Git 提交 | 5 次功能提交 + 初始提交（`541bc37` → `330d26e`），另有本报告与演示脚本提交 |
| 变更规模（自首个源码提交） | 44 个文件、+5,573 / −348 行（不含本报告；含 10 个模块） |
| C# / XAML | C# 40 文件约 8,700 行；XAML 2 文件 |
| PowerShell 模块 | 10 个模块、10 个 `.psm1` 约 3,100 行、51 个公开函数 |
| help 目录条目 | 92 条（含外部工具与前端命令占位） |
| 已安装外部工具 | 约 15 个（winget），`tools` 探测 24 个工具 |
| 安装版体积 | 约 64.6 MB（含 Host、模块与依赖） |
| 典型性能改进 | 主目录 `find`：约 8 秒 → 0.27~0.31 秒；扫描条目 60,000 上限 → 约 7,000 |
| 演示 | `scripts/demo.ps1` 9 个环节，实测记录 84 行（`docs/demo-transcript.txt`），构建 0 警告 0 错误 |

### 5.2 经验与反思

1. **"构建成功"不等于"能用"**：`edit x.md` 打开了什么程序、IME 是否能组合、Low IL 下 `ShellExecute` 会不会失败、`find` 要多久——都必须以真实进程/真实用户操作验证。本项目中多次出现"看起来完成、实际体验不对"的反馈（中文输入两轮、文件夹打开三轮、卡死）。
2. **环境本身就是 bug 来源**：Low 完整性级别（沙箱）导致 `explorer.exe` 0xc0000142、Word/PDF"权限等级不一致"。通过读取进程 Token 完整性（0x1000 vs 0x2000）对照才定性。AI 需要主动检查运行环境，而不是只改代码。
3. **交互设计要顺着用户直觉**：`edit -C/-NoOpen`、`find -O` 等自创参数是开发者视角；用户要的是 `vim 文件`、`open 1`、`read 文件`。帮助应该按"怎么做一件事"组织，而不是罗列命令和参数。
4. **性能与取消是功能的一部分**：8 秒不可取消的 `find` 会被用户直接感知为"卡死"。默认排除大目录 + Ctrl+C 取消 + 更快的 `file-search` 是必须的；同理，后续大输出/长任务还需要进度提示与分段输出。
5. **与 AI 协作的有效方法**：小步提交、每轮给可核对证据（构建输出、无界面实测、日志、耗时对比、截图）、失败时先复现和计时再改代码；把决定权留给码主（要不要顶部信息条、用什么编辑器、默认是否覆盖），AI 负责方案与落地。
6. **文档是产品的一部分**：README / DESIGN / `help` 与实现同步更新；每次用户问"怎么用"，往往说明帮助组织得不够易用，应顺手修文档而非只在对话里回答。

### 5.3 尚未完成与后续路线

- 最初"10 分钟计划"中提到的**批处理进度回调**与 **AI 计划预览确认机制**尚未实现（当前批处理用预览表格 + `-Apply` 替代）；
- 内嵌完整终端尚不支持（当前用 Windows Terminal 外开满足 vim/nvim/less/python 等 TUI；未来可基于 ConPTY + 完整 VT 模拟器实现真正的内嵌终端）；
- Lertaro 的拼音 / 别名搜索、智能父目录回退、使用历史等语法子集未完全覆盖；
- 自动化测试目前以 `scripts/demo.ps1` 的无界面回归脚本 + 人工验收为主，可继续补充单元测试与 CI；
- 设置界面（目前为 `%APPDATA%\TerCmd\config.json` + 环境变量 `TERCMD_EDITOR`）、更多可配置项；
- 更细的进度/取消反馈与大输出分页（终端缓冲区支持滚动，但缺少输出进度显示）。

---

## 附录 A：码主关键指令原文（节选）

> 按时间顺序整理，保留码主原话（个别来自上下文摘要的转述已在正文标注）。

1. 初始需求：设计一个 WPF .NET 10 增强命令行程序 "TerCmd"：全屏半透明终端前端；双击 `~` 显示、`ESC` 隐藏；独立后端进程（命名管道 IPC）；兼容 PowerShell / pwsh；提供 `ai(prompt, outputType)` 返回强类型对象；参考 PowerShell 设计，先说明设计并确认后再实现。
2. "继续"
3. "我希望的是shell不会自动关闭 默认挂起在后台 我按··就立刻显示出来 按esc就隐藏"
4. "启动不了啊"
5. "输入help时 给出常见命令 别名及其解析"
6. "允许使用clr命令清空终端输出 终端顶部会显示终端基本信息"
7. "嗯我不是要这样的 我只是希望每次清空之后都会显示 TerCmd `<版本>` `<终端编号>` `<时间戳>` 新增一个历史记录存档功能"
8. "嗯不要写入appdata 存入软件目录就可以了 请加入Lertaro的搜索兼容 允许打开多个不同的界面 如task1 task2 task3 可以输入task-list 查看列表 输入 task-x进入对应id的任务 任务就相当于不同的标签页"
9. "find之后 我要怎么打开搜出来的文件呢？"
10. "最快见效（10 分钟）：在 PwshSession.InitializeSession() 加入 UTF-8 编码、`tools\` 加入 PATH、`reload-path` 和 `tools` 探测命令；建立内置批处理模块：`modules\TerCmd.Batch\`（PowerShell 脚本改起来极快，不用反复编译 C#），先实现 `file-rename`、`file-organize`、`file-dedup` 和 `img-resize`、`img-convert`（默认带预览表格 + 不覆盖原文件）；后续增强：给 PwshSession 增加批处理进度回调与 ai 计划预览确认机制。这些任务完成了多少"
11. "补完"
12. "更新help"
13. "为什么选择文字会导致文字往旁边轻微挪动？"
14. "这是gemini帮我提出的可能有用的功能 请你帮我也把这些功能加入支持"（附 Gemini 工具清单）
15. "错误: An error occurred trying to start process 'C:\Users\tertledove\Documents\作业\Ch10' … 拒绝访问"（附资源管理器 0xc0000142 截图）
16. "另外 在这个界面使用Alt+Tab会导致程序失去焦点 但也无法切换程序"
17. "还是无法打开文件 word 其他文件都不行 比如pdf会提示权限等级不一致 以及fd要怎么用？能不能help写的易用一些"
18. "没法输入中文了"
19. "目前版本能不能在cmd内直接阅读/创建md txt？"
20. "不能把vim啥的接入吗 以及为什么又没法输入中文了 这到底是什么原因？"
21. "怎么重命名"
22. "推送"
23. "反复卡死"
24. "这个每次都得read edit -C来编辑是不是有点小众变态了 操作台马粪了"
25. "报告中记录AI实现整个软件系统全过程：1）主要与AI交流信息 2）设计的不断完善过程 3）个人作为"码主"对AI完成过程提出各种改进想法 4）可以实际运行演示 生成一份这个的报告"

## 附录 B：提交记录

| 提交 | 日期 | 说明 |
| --- | --- | --- |
| `541bc37` | 2026-12-20 | 添加项目文件（初版源码） |
| `77695f7` | 2026-12-27 | TerCmd：批处理模块、多任务、终端增强与输入法重构（9 个模块、read/edit、多任务、补全、open/reveal、输入栏 TextBox、失焦守卫、UTF-8、帮助/文档） |
| `f93155a` | 2026-12-28 | find 提速：默认跳过 AppData 等大目录并支持 Ctrl+C 取消；帮助/README 更新 |
| `8452fa6` | 2026-12-28 | 编辑体验：直接编辑器命令（vim/vi/nvim/gvim/notepad/code），edit 支持 TERCMD_EDITOR；帮助与 README 改为自然编辑流程 |
| `330d26e` | 2026-12-28 | 移除误提交的 vim 临时文件；.gitignore 忽略 `*.swp` / `*.swo` |
| 本次报告提交 | 2026-12-31 | 新增 AI 开发全过程报告、`scripts/demo.ps1`、`docs/demo-transcript.txt`；`find *.ext` 便利写法（等价扩展名过滤） |

## 附录 C：内置模块与命令一览

| 模块 | 公开命令（函数） | 说明 |
| --- | --- | --- |
| TerCmd.Batch | img-info, img-resize, img-convert, img-compress, img-watermark, img-strip, img-crop, img-rotate, img-join, img-removebg, file-rename, file-organize, file-dedup, file-pack, file-unpack | 图片与文件批处理，默认预览 + `-Apply` |
| TerCmd.Media | media-info, media-convert, media-compress, media-audio, media-clip, media-gif, media-frame | FFmpeg 音视频处理 |
| TerCmd.Photo | photo-info, photo-rename, photo-organize, exif-set | 照片组织与 EXIF |
| TerCmd.Doc | doc-convert, pdf-info, pdf-merge, pdf-split, pdf-encrypt, pdf-compress, pdf-to-image, pdf-to-text | Pandoc / pdfcpu / qpdf + Poppler 可选 |
| TerCmd.Data | json-query, data-filter, data-stats | jq / Miller 数据查询 |
| TerCmd.Net | net-download, media-download | aria2c / yt-dlp |
| TerCmd.Search | text-search, file-search | ripgrep / fd（默认字面量，`-Regex` 才正则） |
| TerCmd.Text | read, edit | Markdown/文本阅读与创建编辑（UTF-8） |
| TerCmd.Session | tools, reload-path, term, vim, vi, nvim, notepad, gvim | 会话工具探测、PATH 刷新、外部终端与编辑器直通 |
| TerCmd.Common | `__tc-*` 内部辅助 | `__tc-tool` / `__tc-has` / `__tc-items` / `__tc-outdir` 等 |

**自定义 Cmdlet**：`Invoke-Ai`（别名 `ai`）、`Get-TerCmdHelp`（别名 `help`）、`Clear-TerCmd`（别名 `clr`）、`Find-TerCmdItem`（别名 `find`/`lfind`）、`Open-Lertaro`（别名 `lertaro`）、`Open-TerCmdPath`（`open`/`reveal` 后端）。

**前端命令**：`task<N>`、`task-list`/`tasks`、`task-close`、`archive`/`arch`、`exit`/`quit`，以及 `clr`、`help` 等与后端共享的命令。
