using System.Management.Automation;
using System.Text;

namespace TerCmd.Host.Cmdlets;

/// <summary>
/// TerCmd help: common commands, aliases and how they resolve.
/// Overrides the PowerShell "help" alias inside the TerCmd session.
/// </summary>
[Cmdlet(VerbsCommon.Get, "TerCmdHelp")]
[Alias("tercmd-help")]
[OutputType(typeof(object))]
public sealed class GetTerCmdHelpCommand : PSCmdlet
{
    private static readonly string[] CommonParameterNames =
    [
        "Verbose", "Debug", "ErrorAction", "WarningAction", "InformationAction", "ProgressAction",
        "ErrorVariable", "WarningVariable", "InformationVariable", "OutVariable", "OutBuffer", "PipelineVariable",
    ];

    private sealed record Entry(string Command, string Resolved, string Description, string Section);

    private static readonly Entry[] Catalog =
    [
        new("ai", "Invoke-Ai", "自然语言 → 强类型对象，可继续走管道", "TerCmd 专属"),
        new("help", "Get-TerCmdHelp", "显示本帮助（help <命令> 查看解析）", "TerCmd 专属"),
        new("find / lfind", "Find-TerCmdItem", "本地文件搜索（兼容 Lertaro 语法子集，结果缓存可用序号调用）", "TerCmd 专属"),
        new("open / reveal / pick", "(会话函数)", "按路径、管道对象或上次 find 的序号打开/定位/取出对象", "TerCmd 专属"),
        new("lertaro", "Open-Lertaro", "把关键字交给 Lertaro 快速搜索窗口", "TerCmd 专属"),
        new("clr / cls / clear", "Clear-TerCmd", "清空屏幕并打印终端标识横幅", "TerCmd 专属"),
        new("task<N>", "(前端命令)", "切换或新建任务（标签页），如 task2", "TerCmd 专属"),
        new("task-list / tasks", "(前端命令)", "列出所有任务及其终端编号、状态、目录", "TerCmd 专属"),
        new("task-close [N]", "(前端命令)", "关闭指定任务（默认当前），至少保留一个", "TerCmd 专属"),
        new("archive / arch", "(前端命令)", "列出历史记录存档；archive <文件名> 查看内容", "TerCmd 专属"),
        new("term", "term", "在新的系统终端窗口运行命令（vim / nvim / less / python / ssh 等交互程序）", "TerCmd 专属"),

        new("img-info", "img-info", "查看图片尺寸/格式/大小", "批处理与工具"),
        new("img-resize", "img-resize", "批量缩放（默认预览，加 -Apply 执行）", "批处理与工具"),
        new("img-convert", "img-convert", "批量转换格式（默认预览，加 -Apply 执行）", "批处理与工具"),
        new("img-compress", "img-compress", "批量压缩体积（默认预览，加 -Apply 执行）", "批处理与工具"),
        new("img-watermark", "img-watermark", "批量加水印（默认预览，加 -Apply 执行）", "批处理与工具"),
        new("img-strip", "img-strip", "清除 EXIF/GPS 元数据（默认预览，加 -Apply 执行）", "批处理与工具"),
        new("img-crop", "img-crop", "裁剪图片（-Geometry WxH+X+Y；默认预览，加 -Apply 执行）", "批处理与工具"),
        new("img-rotate", "img-rotate", "旋转图片（-Angle 角度；默认预览，加 -Apply 执行）", "批处理与工具"),
        new("img-join", "img-join", "拼接多张图片（-Direction horizontal|vertical）", "批处理与工具"),
        new("img-removebg", "img-removebg", "按背景色去背景输出透明 PNG（-Color/-Fuzz）", "批处理与工具"),
        new("file-rename", "file-rename", "批量重命名（默认预览，加 -Apply 执行）", "批处理与工具"),
        new("file-organize", "file-organize", "按分类/扩展名/日期归档（默认预览，加 -Apply 执行）", "批处理与工具"),
        new("file-dedup", "file-dedup", "查重（默认只列出；-Quarantine -Apply 隔离）", "批处理与工具"),
        new("file-pack", "file-pack", "打包 zip/7z（-Password 加密 / -VolumeSize 分卷；默认预览）", "批处理与工具"),
        new("file-unpack", "file-unpack", "解压归档（zip/7z/rar/tar；默认预览，加 -Apply 执行）", "批处理与工具"),
        new("tools", "tools", "探测外部工具并显示 tools 目录", "批处理与工具"),
        new("reload-path", "reload-path", "刷新 PATH（tools 优先）并重载内置模块", "批处理与工具"),

        new("media-info", "media-info", "读取媒体信息（ffprobe：时长/分辨率/编码）", "音视频（FFmpeg）"),
        new("media-convert", "media-convert", "转码（-To 格式；默认预览，加 -Apply 执行）", "音视频（FFmpeg）"),
        new("media-compress", "media-compress", "压缩视频体积（默认预览，加 -Apply 执行）", "音视频（FFmpeg）"),
        new("media-audio", "media-audio", "提取音频（mp3/aac/m4a/wav/flac/opus）", "音视频（FFmpeg）"),
        new("media-clip", "media-clip", "裁剪片段（-Start/-Duration/-End）", "音视频（FFmpeg）"),
        new("media-gif", "media-gif", "视频转 GIF（-Fps/-Width；默认预览，加 -Apply 执行）", "音视频（FFmpeg）"),
        new("media-frame", "media-frame", "视频截帧（-Time 单帧 / -Every -Count 多帧）", "音视频（FFmpeg）"),

        new("photo-info", "photo-info", "读取照片 EXIF：拍摄时间/相机/尺寸/GPS", "照片与 EXIF（ExifTool）"),
        new("photo-rename", "photo-rename", "按拍摄时间重命名照片（模板 {date}/{time}/{001}/{name}）", "照片与 EXIF（ExifTool）"),
        new("photo-organize", "photo-organize", "按拍摄时间归档照片（year/year-month/date；默认预览）", "照片与 EXIF（ExifTool）"),
        new("exif-set", "exif-set", "写入 EXIF 标签（输出副本到 _exif；默认预览）", "照片与 EXIF（ExifTool）"),

        new("doc-convert", "doc-convert", "文档互转（Pandoc：md/docx/html/epub/rtf/odt/txt/pdf）", "文档与 PDF（Pandoc / pdfcpu / qpdf / Poppler）"),
        new("pdf-info", "pdf-info", "读取 PDF 信息（页数/版本/页面大小/大小）", "文档与 PDF（Pandoc / pdfcpu / qpdf / Poppler）"),
        new("pdf-merge", "pdf-merge", "合并多个 PDF（默认预览，加 -Apply 执行）", "文档与 PDF（Pandoc / pdfcpu / qpdf / Poppler）"),
        new("pdf-split", "pdf-split", "拆分 PDF（-Span N 每 N 页一个；默认每页一个）", "文档与 PDF（Pandoc / pdfcpu / qpdf / Poppler）"),
        new("pdf-encrypt", "pdf-encrypt", "加密 PDF（AES-256，-Password/-OwnerPassword）", "文档与 PDF（Pandoc / pdfcpu / qpdf / Poppler）"),
        new("pdf-compress", "pdf-compress", "压缩 PDF 体积（默认预览，加 -Apply 执行）", "文档与 PDF（Pandoc / pdfcpu / qpdf / Poppler）"),
        new("pdf-to-image", "pdf-to-image", "PDF 转图片（-Format png|jpg -Dpi -First -Last）", "文档与 PDF（Pandoc / pdfcpu / qpdf / Poppler）"),
        new("pdf-to-text", "pdf-to-text", "PDF 转文本（pdftotext）", "文档与 PDF（Pandoc / pdfcpu / qpdf / Poppler）"),

        new("json-query", "json-query", "jq 过滤/转换 JSON（-Filter；支持管道输入）", "数据处理（jq / Miller）"),
        new("data-filter", "data-filter", "Miller 过滤结构化数据（CSV/TSV/JSON）", "数据处理（jq / Miller）"),
        new("data-stats", "data-stats", "Miller 统计数值列（count/sum/mean/min/max）", "数据处理（jq / Miller）"),

        new("net-download", "net-download", "aria2c 批量下载 URL（默认预览，加 -Apply 下载）", "下载（yt-dlp / aria2c）"),
        new("media-download", "media-download", "yt-dlp 下载视频/音频（-Audio / -Quality）", "下载（yt-dlp / aria2c）"),

        new("text-search", "text-search", "ripgrep 快速搜文本内容（表格：文件/行/内容）", "快速检索（ripgrep / fd）"),
        new("file-search", "file-search", "fd 快速查找文件/目录（带序号与 PSPath）", "快速检索（ripgrep / fd）"),

        new("read", "read", "在终端里阅读文本/Markdown（md 着色；-First/-Tail/-All/-Raw）", "文本与 Markdown"),
        new("edit", "edit", "新建/写入/打开 txt/md（-Content/-Template/-NoOpen/-Force；可管道）", "文本与 Markdown"),
        new("exit / quit", "(前端命令)", "退出 TerCmd（关闭窗口不会退出）", "TerCmd 专属"),

        new("ls / dir / gci", "Get-ChildItem", "列出文件与目录", "文件与目录"),
        new("cd / chdir", "Set-Location", "切换当前目录", "文件与目录"),
        new("pwd / gl", "Get-Location", "显示当前目录", "文件与目录"),
        new("cat / gc / type", "Get-Content", "读取文本文件内容", "文件与目录"),
        new("mkdir / md", "New-Item", "新建目录或文件", "文件与目录"),
        new("rm / del / rd", "Remove-Item", "删除文件或目录", "文件与目录"),
        new("cp / copy", "Copy-Item", "复制文件或目录", "文件与目录"),
        new("mv / move", "Move-Item", "移动或重命名", "文件与目录"),
        new("ren / rni", "Rename-Item", "重命名文件或目录（批量重命名用 file-rename）", "文件与目录"),
        new("ii", "Invoke-Item", "用默认程序打开", "文件与目录"),
        new("start", "Start-Process", "启动外部程序", "文件与目录"),

        new("where / ?", "Where-Object", "按条件筛选管道对象", "管道与文本"),
        new("select", "Select-Object", "选择属性 / 前 N 条", "管道与文本"),
        new("sort", "Sort-Object", "排序", "管道与文本"),
        new("group", "Group-Object", "分组统计", "管道与文本"),
        new("measure", "Measure-Object", "计数/求和/平均", "管道与文本"),
        new("foreach / %", "ForEach-Object", "对每个对象执行脚本块", "管道与文本"),
        new("tee", "Tee-Object", "输出分流到变量或文件", "管道与文本"),
        new("sls / select-string", "Select-String", "文本匹配（类似 grep）", "管道与文本"),
        new("echo / write", "Write-Output", "输出对象到管道", "管道与文本"),

        new("ps / gps", "Get-Process", "列出进程", "进程与系统"),
        new("kill / spps", "Stop-Process", "结束进程", "进程与系统"),
        new("history / h", "Get-History", "命令历史", "进程与系统"),
        new("man", "Get-Help", "PowerShell 官方帮助", "进程与系统"),
        new("curl / wget / iwr", "Invoke-WebRequest", "HTTP 请求", "进程与系统"),

        new("fd", "fd", "外部工具：快速查文件（推荐用 file-search 得到表格结果）", "外部工具（也可直接使用）"),
        new("rg", "rg", "外部工具：快速搜文本（推荐用 text-search 得到表格结果）", "外部工具（也可直接使用）"),
        new("jq / mlr", "jq / mlr", "外部工具：JSON/CSV 查询（推荐 json-query / data-filter / data-stats）", "外部工具（也可直接使用）"),
        new("magick", "magick", "外部工具：图片处理（推荐 img-* 命令，默认预览+不覆盖）", "外部工具（也可直接使用）"),
        new("ffmpeg / ffprobe", "ffmpeg / ffprobe", "外部工具：音视频（推荐 media-* 命令）", "外部工具（也可直接使用）"),
        new("exiftool", "exiftool", "外部工具：照片 EXIF（推荐 photo-* / img-strip / exif-set）", "外部工具（也可直接使用）"),
        new("pandoc", "pandoc", "外部工具：文档转换（推荐 doc-convert）", "外部工具（也可直接使用）"),
        new("pdfcpu / qpdf", "pdfcpu / qpdf", "外部工具：PDF 处理（推荐 pdf-* 命令）", "外部工具（也可直接使用）"),
        new("7z", "7z", "外部工具：压缩/解压（推荐 file-pack / file-unpack）", "外部工具（也可直接使用）"),
        new("yt-dlp / aria2c", "yt-dlp / aria2c", "外部工具：下载（推荐 media-download / net-download）", "外部工具（也可直接使用）"),
    ];

    [Parameter(Position = 0, HelpMessage = "要解析的命令或别名；省略则显示常用命令总览")]
    public string? Name { get; set; }

    protected override void ProcessRecord()
    {
        if (!string.IsNullOrWhiteSpace(Name))
        {
            ShowDetail(Name.Trim());
            return;
        }

        ShowOverview();
    }

    private void ShowOverview()
    {
        WriteObject("TerCmd 帮助");
        WriteObject("  · 直接输入命令，Enter 执行；Tab / Shift+Tab 自动补全（命令、路径、参数、变量）");
        WriteObject("  · ESC 隐藏到后台；双击 ~ 或 Ctrl+Alt+Space 唤出；clr 清屏；archive 看历史存档");
        WriteObject("  · 想看某个命令怎么用：help <命令>  例如 help open / help find / help file-search / help img-resize");

        WriteObject(string.Empty);
        WriteObject("【常用示例】");
        WriteObject("  找文件    file-search report                  # 名字里含 report 的文件/目录");
        WriteObject("            file-search -Extension pdf           # 所有 PDF；结果带序号，可直接 open 1");
        WriteObject("            find *.pdf                            # Lertaro 语法搜索（支持 !排除 / ^前缀 / $后缀 / a|b 或）");
        WriteObject("  打开      open 1                                # 打开最近一次 find / file-search 的第 1 条");
        WriteObject("            open .\\README.md                      # 文件用默认程序打开（Word / PDF / 图片 等）");
        WriteObject("            open .\\docs                           # 目录：直接进入（等同 cd）");
        WriteObject("            find *.pdf | Select-Object -First 1 | open");
        WriteObject("  重命名    ren old.txt new.txt                  # 单个重命名（rename 文件/目录；= Rename-Item）");
        WriteObject("            批量重命名：help file-rename          # 默认只预览，加 -Apply 执行（-Prefix/-Suffix/-Replace/-Template）");
        WriteObject("  搜文本    text-search TODO                      # 当前目录搜文本；结果是 文件/行/内容 表格");
        WriteObject("            text-search TODO -Include *.cs        # 只搜 .cs；也可加路径：text-search TODO src");
        WriteObject("  批处理    find *.png | img-resize -MaxWidth 1600        # 默认只输出预览表格，不改文件");
        WriteObject("            find *.png | img-resize -MaxWidth 1600 -Apply  # 确认后加 -Apply 才执行");
        WriteObject("            find *.md | doc-convert docx -Apply          # Word/PDF/图片等：help 查看对应命令");
        WriteObject("  编辑      edit README.md                       # 用默认编辑器打开（.md→花笺 / .txt→记事本 等）");
        WriteObject("            vim README.md                        # Vim 编辑（新终端窗口；notepad / code / gvim 直接可用）");
        WriteObject("            code README.md                       # VS Code；notepad notes.txt 记事本；gvim 亦可");
        WriteObject("            read README.md                       # 终端里读 md（标题/加粗/代码/列表着色）");
        WriteObject("            read notes.txt -Tail 30              # 看 txt 末尾 30 行（-First N / -All / -Raw）");
        WriteObject("            edit todo.txt -Content \"内容\" -NoOpen  # 仅脚本/管道写文件时用（不打开编辑器）");
        WriteObject("            term vim notes.md                    # vim / less / python 等交互程序：在独立终端窗口运行");
        WriteObject("  AI        Get-ChildItem | ai \"总结这个目录\" -As @{ Summary='string'; FileCount='int' }");
        WriteObject("  任务      task2 新建标签页 · task-list 看列表 · task1 切回 · task-close 关闭");
        WriteObject("  存档      archive 列表 · archive 文件名片段 查看内容");

        WriteObject(string.Empty);
        WriteObject("【命令速查】（别名 → 真实命令；用法细节输入 help <命令>）");
        foreach (var section in Catalog.GroupBy(entry => entry.Section))
        {
            WriteObject(string.Empty);
            WriteObject("· " + section.Key);
            var rows = new List<PSObject>();
            foreach (var entry in section)
            {
                var row = NewRow("TerCmd.HelpEntry");
                row.Properties.Add(new PSNoteProperty("命令", entry.Command));
                row.Properties.Add(new PSNoteProperty("解析为", entry.Resolved));
                row.Properties.Add(new PSNoteProperty("说明", entry.Description));
                rows.Add(row);
            }

            WriteObject(rows, enumerateCollection: true);
        }

        WriteObject(string.Empty);
        WriteObject("【更多】");
        WriteObject("  help <命令>          查看用法、参数和示例（help open / help file-search / help fd / help pdf-merge / help ai）");
        WriteObject("  help fd / help rg    外部工具（ripgrep / fd）本身的用法");
        WriteObject("  Tab / Shift+Tab      自动补全并循环候选；↑ / ↓ 翻历史命令");
        WriteObject("  Get-Alias            列出全部 PowerShell 别名；Get-Help <命令> -Examples 查看官方示例");
        WriteObject("  批处理约定：默认只预览，加 -Apply 才执行；输出到新目录不覆盖原文件；缺外部工具用 tools 看安装提示");
    }

    private static Entry? FindCatalogEntry(string name)
    {
        var lower = name.ToLowerInvariant();
        foreach (var entry in Catalog)
        {
            foreach (var rawAlias in entry.Command.Split(" / "))
            {
                var alias = rawAlias.Trim();
                if (alias.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }

                if (alias.Length > 0 && name.StartsWith(alias + " ", StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }

                if (alias.EndsWith(">", StringComparison.Ordinal) && entry.Command.StartsWith("task<N>", StringComparison.Ordinal)
                    && lower.StartsWith("task", StringComparison.Ordinal) && lower.Length > 4 && lower[4..].All(char.IsDigit))
                {
                    return entry;
                }

                if (alias.EndsWith("[N]", StringComparison.Ordinal)
                    && name.StartsWith(alias[..^3], StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }

            if (!string.IsNullOrEmpty(entry.Resolved) && !entry.Resolved.StartsWith('(')
                && entry.Resolved.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    private void ShowFrontendHelp(string name, Entry entry)
    {
        var rows = new List<PSObject>();
        void Add(string key, string value)
        {
            var row = NewRow("TerCmd.HelpDetail");
            row.Properties.Add(new PSNoteProperty("属性", key));
            row.Properties.Add(new PSNoteProperty("值", value));
            rows.Add(row);
        }

        Add("名称", entry.Command);
        Add("类型", "TerCmd 前端命令（由界面处理，不经过 PowerShell）");
        Add("说明", entry.Description);
        WriteObject(string.Empty);
        WriteObject($"【{name}】");
        WriteObject(rows, enumerateCollection: true);

        var lower = name.ToLowerInvariant();
        if (lower.StartsWith("task-close", StringComparison.Ordinal))
        {
            WriteObject("  用法：task-close [任务号]  关闭指定任务，省略则关闭当前任务；至少保留一个任务。");
        }
        else if (lower.StartsWith("tasks", StringComparison.Ordinal) || lower.StartsWith("task-list", StringComparison.Ordinal))
        {
            WriteObject("  列出全部任务：任务号、终端编号、状态（就绪/运行中/未连接）、创建时间、目录；* 表示当前任务。");
            WriteObject("  每个任务有独立的 PowerShell 会话、屏幕内容、输入历史、清屏横幅编号和存档文件。");
        }
        else if (lower.StartsWith("task", StringComparison.Ordinal))
        {
            WriteObject("  用法：task<N>  切换到任务 N；不存在时自动新建（独立会话）。");
            WriteObject("  例：task1 切回第一个任务；task2 新建第二个任务；task-list 查看列表。");
        }
        else if (lower.StartsWith("archive", StringComparison.Ordinal) || lower.StartsWith("arch", StringComparison.Ordinal))
        {
            WriteObject("  用法：archive 列出最近 20 个存档和当前任务存档路径；archive <文件名片段> 查看内容（最多前 300 行）。");
            WriteObject("  存档目录固定在软件目录的 archive\\ 下，清屏不会丢失历史。");
        }
        else if (lower is "exit" or "quit")
        {
            WriteObject("  退出整个 TerCmd（也可以用托盘菜单「退出 TerCmd」）；关闭窗口/ESC 只会隐藏到后台。");
        }
    }

    private static readonly Dictionary<string, string[]> SessionFunctionHelp = new(StringComparer.OrdinalIgnoreCase)
    {
        ["open"] =
        [
            "用法：open <路径 | find 序号 | 管道对象>  文件用默认程序打开；目录则直接进入（Set-Location，等同 cd）。",
            "例：find README -First 3  然后  open 1        # 打开最近一次 find 的第 1 个结果",
            "例：find README | Select-Object -First 1 | open",
            "例：open .\\README.md ；open .\\docs ；open C:\\Users\\me\\Documents\\作业\\Ch10",
            "失焦时 TerCmd 自动隐藏到后台（hideOnFocusLost），按 ~~ 或 Ctrl+Alt+Space 可再唤出。",
        ],
        ["reveal"] =
        [
            "用法：reveal <路径 | find 序号 | 管道对象>  在资源管理器中选中该文件/目录；Shell 不可用时进入所在目录。",
            "例：find README | Select-Object -First 1 | reveal ；reveal 1",
        ],
        ["pick"] =
        [
            "用法：pick <find 序号>  按上次 find 的序号取回真实 FileInfo，可继续管道。",
            "例：$f = pick 2; $f | Get-Content -TotalCount 5 ；pick 1 | Copy-Item -Destination .\\tmp",
        ],
        ["tools"] =
        [
            "用法：tools [-Detailed]  探测常用外部工具（magick/ffmpeg/ffprobe/oxipng/exiftool/7z/python/node/git/pwsh）。",
            "显示状态、路径、安装提示和 tools 目录位置；-Detailed 额外显示版本号。",
            "外部工具缺失时：把便携版放进 <软件目录>\\tools\\ 后执行 reload-path，或按提示用 winget 安装。",
        ],
        ["reload-path"] =
        [
            "用法：reload-path  刷新 PATH（把 tools 目录放到最前）并重新加载内置模块（TerCmd.Batch / TerCmd.Session）。",
            "放入新工具或修改了模块脚本后执行；随后输出步骤/结果表并列出当前可用工具。",
        ],
    };

    private static readonly Dictionary<string, string[]> ToolHelp = new(StringComparer.OrdinalIgnoreCase)
    {
        ["media-info"] = ["读取媒体信息（ffprobe）：media-info .；find *.mp4 | media-info；-Recurse 递归。支持视频与音频文件。"],
        ["media-convert"] = ["转码：find *.mov | media-convert mp4                  # 预览", "find *.mov | media-convert mp4 -Apply               # 执行 → _converted/", "可选：-VideoCodec libx264|libx265|libvpx-vp9|libsvtav1|copy -AudioCodec aac|libmp3lame|libopus|copy -Crf 23 -MaxWidth 1280 -MaxHeight 720"],
        ["media-compress"] = ["压缩视频：find *.mp4 | media-compress                 # 预览（CRF 28、最大宽 1280、mp4）", "find *.mp4 | media-compress -Crf 30 -MaxWidth 1080 -To webm -Apply"],
        ["media-audio"] = ["提取音频：find *.mp4 | media-audio mp3               # 预览", "find *.mp4 | media-audio mp3 -Apply                 # 执行 → _audio/（可选 aac/m4a/wav/flac/opus）"],
        ["media-clip"] = ["裁剪片段：find *.mp4 | media-clip -Start 00:00:10 -Duration 00:00:30      # 预览", "find *.mp4 | media-clip -Start 00:00:10 -End 00:01:00 -Reencode -Apply  # 精确裁剪（重编码）", "默认 -c copy 秒切；不加 -Reencode 时不重编码。"],
        ["media-gif"] = ["转 GIF：find *.mp4 | media-gif                       # 预览（12fps 宽 480）", "find *.mp4 | media-gif -Fps 15 -Width 640 -Start 00:00:05 -Duration 00:00:08 -Apply"],
        ["media-frame"] = ["截帧：find *.mp4 | media-frame                       # 预览（时间点 1s 单帧 png）", "find *.mp4 | media-frame -Time 00:00:05 -Format jpg -Apply", "find *.mp4 | media-frame -Every 10 -Count 5 -Width 640 -Apply   # 每 10 秒一帧共 5 帧"],
        ["photo-info"] = ["读取 EXIF：find *.jpg | photo-info；photo-info photos -Recurse；输出拍摄时间/相机/尺寸/GPS/路径。"],
        ["photo-rename"] = ["按拍摄时间重命名：find *.jpg | photo-rename              # 预览，模板 {date}_{001}", "find *.jpg | photo-rename -Template '{date}_{time}_{name}' -Apply", "令牌：{date}=yyyyMMdd {time}=HHmmss {001}=序号 {name}=原名；无拍摄时间时用文件修改时间。"],
        ["photo-organize"] = ["按拍摄时间归档：find *.jpg | photo-organize            # 预览（移动，按年\\月）", "find *.jpg | photo-organize -By date -Copy -OutDir photos -Apply", "-By year|year-month|date；默认移动，-Copy 复制。"],
        ["exif-set"] = ["写入 EXIF：find *.jpg | exif-set DateTimeOriginal '2024:01:02 03:04:05'   # 预览", "find *.jpg | exif-set Artist 'TerCmd' -Apply        # 输出副本到 _exif/，不改原文件", "常用标签：DateTimeOriginal / CreateDate / Artist / Copyright / Comment / UserComment / GPSLatitude / GPSLongitude / GPSPosition；需要 exiftool。"],
        ["doc-convert"] = ["文档互转：find *.md | doc-convert docx                # 预览", "find *.md | doc-convert docx -Apply                 # 执行 → _converted/", "Get-ChildItem *.docx | doc-convert md -Apply", "支持 md/docx/html/epub/rtf/odt/txt/pdf；PDF 输出需要 LaTeX 引擎。"],
        ["pdf-info"] = ["读取 PDF 信息：find *.pdf | pdf-info；优先 pdfinfo（Poppler），其次 qpdf --show-npages。"],
        ["pdf-merge"] = ["合并 PDF：find *.pdf | pdf-merge                     # 预览 → _pdf/merged.pdf", "find *.pdf | pdf-merge -OutFile all.pdf -Apply", "需要 pdfcpu（优先）或 qpdf。"],
        ["pdf-split"] = ["拆分 PDF：pdf-split manual.pdf                        # 预览（每页一个文件 → _split/<名>/）", "pdf-split manual.pdf -Span 5 -Apply                  # 每 5 页一个文件"],
        ["pdf-encrypt"] = ["加密 PDF：pdf-encrypt '密码' report.pdf              # 预览", "pdf-encrypt '用户密码' report.pdf -OwnerPassword '所有者密码' -Apply", "AES-256，输出 _pdf/<名>_encrypted.pdf；需要 pdfcpu 或 qpdf。"],
        ["pdf-compress"] = ["压缩 PDF：find *.pdf | pdf-compress                  # 预览", "find *.pdf | pdf-compress -Apply                     # → _compressed/<名>_optimized.pdf"],
        ["pdf-to-image"] = ["PDF 转图片：pdf-to-image manual.pdf                  # 预览（全部页 png 150dpi）", "pdf-to-image manual.pdf -Format jpg -Dpi 200 -First 1 -Last 3 -Apply", "输出到 _pdfimg/<名>-01.png…；需要 Poppler pdftoppm。"],
        ["pdf-to-text"] = ["PDF 转文本：find *.pdf | pdf-to-text                 # 预览", "find *.pdf | pdf-to-text -Apply                      # → _pdftxt/<名>.txt（UTF-8）"],
        ["json-query"] = ["jq 查询：json-query '.items[] | .name' data.json", "Get-Content package.json | json-query '.dependencies'", "json-query '.items | length' data.json；结果为 JSON 时自动解析为对象/表格；-Raw 返回原始文本。"],
        ["data-filter"] = ["Miller 过滤：data-filter '$amount > 100' sales.csv", "Import-Csv sales.csv | data-filter '$amount > 100'", "data-filter '$status == \"ok\"' -Format tsv data.tsv；输出 CSV 解析为对象。"],
        ["data-stats"] = ["Miller 统计：data-stats amount sales.csv", "data-stats amount,quantity -Format json data.json", "统计 count/sum/mean/min/max。"],
        ["net-download"] = ["aria2c 下载：net-download 'https://example.com/a.zip'              # 预览", "net-download 'https://example.com/a.zip' 'https://example.com/b.zip' -Apply", "输出到 _downloads/（-OutDir 可改）。"],
        ["media-download"] = ["yt-dlp 下载：media-download 'https://example.com/video'           # 预览", "media-download 'https://example.com/video' -Quality 720 -Apply", "media-download 'https://example.com/video' -Audio -Apply     # 仅音频 mp3"],
        ["text-search"] = [
            "搜文本（底层是 ripgrep/rg）：text-search TODO                 # 当前目录搜 TODO（按字面量，不担心特殊字符）",
            "  text-search TODO -Include *.cs          # 只搜 .cs 文件；也可加路径：text-search TODO src",
            "  text-search error -Hidden -NoIgnore     # 含隐藏文件 / 忽略 .gitignore",
            "  text-search 'class\\s+\\w+' -Regex        # 需要正则时加 -Regex",
            "  text-search TODO -First 50              # 最多返回 50 条",
            "结果是 文件 / 行 / 内容 表格；可 | open 打开第一个匹配的文件。rg 本身用法见 help rg。",
        ],
        ["file-search"] = [
            "找文件（底层是 fd）：file-search report            # 名字里含 report 的文件/目录（按字面量）",
            "  file-search -Extension pdf             # 所有 PDF；-Extension 可写多个，如 -Extension ps1,psm1",
            "  file-search config -Type folder        # 只找目录（-Type file 只找文件）",
            "  file-search app -Hidden                # 包含隐藏文件；-NoIgnore 忽略 .gitignore",
            "  file-search 'a.c' -Regex               # 需要正则时加 -Regex",
            "  file-search report -Path C:\\Users      # 指定搜索目录（默认当前目录）",
            "结果带 序号/大小/修改时间；可 open 1（文件→打开，目录→进入）或 | reveal。fd 本身用法见 help fd。",
        ],
        ["read"] = [
            "在终端里阅读文本 / Markdown（无需外部工具）：",
            "  read README.md                 # md 着色显示（标题/加粗/行内代码/列表/引用/代码块）",
            "  read notes.txt                 # txt 原样显示",
            "  read app.log -Tail 40          # 看末尾 40 行（-First 50 看开头）",
            "  read README.md -All            # 默认最多显示 600 行，-All 看全部",
            "  read README.md -Raw            # 不渲染，纯文本原样输出",
            "长文本用 PageUp/PageDown、滚轮回看；文件超过 600 行会提示如何继续。",
        ],
        ["edit"] = [
            "日常编辑：直接 edit <文件> 用默认编辑器打开（按文件关联：.md→花笺、.txt→记事本 等），不写内容、纯打开。",
            "  edit README.md                 # 用默认编辑器打开",
            "  vim README.md                  # Vim（独立终端窗口；需已装 vim：winget install vim.vim）",
            "  gvim README.md                 # 图形版 Vim；notepad notes.txt 记事本；code notes.md VS Code",
            "  $env:TERCMD_EDITOR = 'code'    # 让 edit 改用指定编辑器（vim/nvim/code/notepad/任意 exe 名）",
            "注意：下面这些只用于脚本 / 管道写文件，不是日常编辑方式：",
            "  edit notes.md -Template                # 新建 md + 标题模板并打开",
            "  edit todo.txt -Content \"买牛奶\" -NoOpen  # 只写入，不打开编辑器",
            "  \"第一行\",\"第二行\" | edit list.txt -NoOpen  # 从管道写入",
            "  edit notes.md -Content \"...\" -Force    # 覆盖已有文件",
            "也完全兼容 PowerShell 原生写法：cat/Get-Content 读、Set-Content、'>' 重定向、notepad、code 等。",
        ],
        ["term"] = [
            "把需要真实控制台的交互程序交给新的系统终端窗口（Windows Terminal）运行：",
            "  vim README.md              # 等价于 term vim README.md（vim / vi / nvim 已内置直通）",
            "  gvim README.md             # 图形版 Vim（直接窗口，不在终端里）",
            "  term less notes.txt        # 分页查看；term python 交互式 Python；term pwsh 新窗口",
            "工作目录沿用当前目录；新窗口获得焦点后 TerCmd 自动隐藏到后台，关闭窗口后按 ~~ 回来。",
            "说明：TerCmd 自身是行式输出终端（颜色/表格/宽字符），不是全屏 VT100 模拟器，所以 vim 这类全屏 TUI 不能在嵌入输入行里跑；用 vim/term 即可。",
            "简单编辑也可以直接 edit <文件>、code <文件>、notepad <文件>、gvim <文件>。",
        ],
        ["fd"] = [
            "fd 是快速文件/目录查找工具（默认是正则）。TerCmd 里更省心的是 file-search <关键字>（输出表格、可 open 1）。",
            "直接用法：fd <文字或正则> [目录]",
            "  fd pdf                 # 名字含 pdf 的文件/目录",
            "  fd -F report           # -F 按字面量匹配（不做正则）",
            "  fd -e pdf              # 所有 .pdf 文件（可多个 -e cs -e ps1）",
            "  fd -t d config         # 只找目录（-t f 只找文件）",
            "  fd -H                  # 包含隐藏文件；-I / --no-ignore 忽略 .gitignore",
            "  fd -d 2 test           # 最多 2 层目录",
            "结果是一行一个相对路径；在 TerCmd 里用 file-search 更顺手，详见 help file-search。",
        ],
        ["rg"] = [
            "rg 是快速文本搜索工具（grep 替代；默认是正则）。TerCmd 里更省心的是 text-search <关键字>（输出表格）。",
            "直接用法：rg <文字或正则> [目录]",
            "  rg TODO                # 当前目录搜 TODO",
            "  rg -F 'a+b'            # -F 按字面量匹配（不做正则）",
            "  rg -i error *.log      # -i 忽略大小写；可指定文件/目录",
            "  rg -g '*.cs' class     # 只搜 .cs",
            "  rg -n --no-heading x   # 显示 文件:行号:内容",
            "结果是一行一个匹配；在 TerCmd 里用 text-search 更顺手（表格 + 可 | open），详见 help text-search。",
        ],
    };

    private bool ShowToolHelp(string name)
    {
        var key = name;
        if (!ToolHelp.ContainsKey(key) && key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            key = key[..^4];
        }

        if (!ToolHelp.TryGetValue(key, out var lines))
        {
            return false;
        }

        WriteObject(string.Empty);
        WriteObject($"【{name} 用法】");
        foreach (var line in lines)
        {
            WriteObject("  " + line);
        }

        return true;
    }

    private bool ShowSessionFunctionHelp(string name)
    {
        if (!SessionFunctionHelp.TryGetValue(name, out var lines))
        {
            return false;
        }

        WriteObject(string.Empty);
        WriteObject($"【{name}】");
        foreach (var line in lines)
        {
            WriteObject("  " + line);
        }

        return true;
    }

    private void ShowDetail(string name)
    {
        var catalogEntry = FindCatalogEntry(name);
        var command = SessionState.InvokeCommand.GetCommand(name, CommandTypes.All);
        if (command is null)
        {
            if (catalogEntry is null)
            {
                WriteError(new ErrorRecord(
                    new CommandNotFoundException($"未找到命令 '{name}'。它可能是外部程序，或尚未安装。"),
                    "CommandNotFound",
                    ErrorCategory.ObjectNotFound,
                    name));
                return;
            }

            ShowFrontendHelp(name, catalogEntry);
            return;
        }

        var summary = new List<PSObject>();
        void Add(string key, string value)
        {
            var row = NewRow("TerCmd.HelpDetail");
            row.Properties.Add(new PSNoteProperty("属性", key));
            row.Properties.Add(new PSNoteProperty("值", value));
            summary.Add(row);
        }

        Add("名称", command.Name);
        Add("类型", DescribeType(command));

        CommandInfo? resolved = null;
        if (command is AliasInfo alias)
        {
            Add("别名定义", alias.Definition);
            resolved = SessionState.InvokeCommand.GetCommand(alias.Definition, CommandTypes.All);
            Add("解析为", resolved is null ? alias.Definition : $"{resolved.Name}（{DescribeType(resolved)}）");
        }
        else
        {
            resolved = command;
        }

        switch (resolved)
        {
            case CmdletInfo cmdlet:
                Add("实现", cmdlet.ImplementingType?.FullName ?? cmdlet.Name);
                break;
            case FunctionInfo function:
                Add("来源", "函数（PowerShell 脚本定义）");
                _ = function;
                break;
            case ExternalScriptInfo script:
                Add("脚本路径", script.Path);
                break;
            case ApplicationInfo application:
                Add("可执行文件", application.Path);
                break;
            case AliasInfo nestedAlias:
                Add("别名指向", nestedAlias.Definition);
                break;
        }

        var catalogForCommand = catalogEntry ?? Catalog.FirstOrDefault(entry =>
            entry.Command.Split(" / ").Any(aliasName => aliasName.Trim().Equals(command.Name, StringComparison.OrdinalIgnoreCase)));
        if (catalogForCommand is not null)
        {
            Add("说明", catalogForCommand.Description);
        }

        WriteObject(string.Empty);
        WriteObject($"【{name} 的解析】");
        WriteObject(summary, enumerateCollection: true);

        if (resolved is CmdletInfo or FunctionInfo)
        {
            ShowParameters(resolved);
        }

        if (resolved?.Name.Equals("Invoke-Ai", StringComparison.OrdinalIgnoreCase) == true)
        {
            ShowAiHelp();
            return;
        }

        if (resolved?.Name.Equals("Find-TerCmdItem", StringComparison.OrdinalIgnoreCase) == true)
        {
            ShowFindHelp();
            return;
        }

        if (resolved is FunctionInfo && IsBatchCommand(resolved.Name))
        {
            ShowBatchHelp(resolved.Name);
            return;
        }

        if (resolved is FunctionInfo && ShowSessionFunctionHelp(resolved.Name))
        {
            return;
        }

        if (resolved is FunctionInfo && ShowToolHelp(resolved.Name))
        {
            return;
        }

        if (resolved is ApplicationInfo && ShowToolHelp(resolved.Name))
        {
            return;
        }

        if (resolved?.Name.Equals("Clear-TerCmd", StringComparison.OrdinalIgnoreCase) == true)
        {
            WriteObject(string.Empty);
            WriteObject("【清屏】清空输出并打印一行 TerCmd <版本> <终端编号> <时间戳>；历史仍写入 archive 存档。");
            WriteObject("  等同：clr / cls / clear / Clear-Host / Ctrl+L");
            return;
        }

        WriteObject(string.Empty);
        WriteObject($"提示：Get-Help {command.Name} -Examples 查看官方示例；Get-Alias {command.Name} 查看别名来源。");
    }

    private static readonly HashSet<string> BatchCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "img-info", "img-resize", "img-convert", "img-compress", "img-watermark", "img-strip",
        "img-crop", "img-rotate", "img-join", "img-removebg",
        "file-rename", "file-organize", "file-dedup", "file-pack", "file-unpack",
    };

    private static bool IsBatchCommand(string name) => BatchCommands.Contains(name);

    private void ShowBatchHelp(string name)
    {
        WriteObject(string.Empty);
        WriteObject("【批处理命令行为】");
        WriteObject("  默认只输出预览表格（状态=预览），不会修改任何文件；确认无误后加 -Apply 才真正执行。");
        WriteObject("  -WhatIf 同样为预览（安全）；输出默认写入新目录（_resized/_converted/...），不覆盖原文件。");
        WriteObject("  支持管道：find *.jpg | img-resize -MaxWidth 1600 -Apply；也支持 -Path 目录 / -Recurse。");
        WriteObject("  外部工具：img-* 需要 magick（体积压缩可配 oxipng / jpegoptim / cwebp）；file-pack 7z 与 file-unpack 需要 7z；缺失时用 tools 查看、把便携版放进 tools 目录后 reload-path。");
        switch (name.ToLowerInvariant())
        {
            case "img-resize":
                WriteObject("  例：Get-ChildItem *.png | img-resize -MaxWidth 1600 -MaxHeight 1600        # 预览");
                WriteObject("      Get-ChildItem *.png | img-resize -MaxWidth 1600 -Apply              # 执行");
                break;
            case "img-convert":
                WriteObject("  例：find *.jpg | img-convert webp                                   # 预览");
                WriteObject("      find *.jpg | img-convert webp -Apply                            # 执行");
                break;
            case "img-compress":
                WriteObject("  例：find *.png | img-compress -Apply");
                break;
            case "img-watermark":
                WriteObject("  例：Get-ChildItem *.jpg | img-watermark \"TerCmd\" -Apply");
                break;
            case "img-strip":
                WriteObject("  例：find *.jpg | img-strip -Apply");
                break;
            case "file-rename":
                WriteObject("  例：Get-ChildItem *.log | file-rename -Prefix 2026- -Apply");
                WriteObject("      Get-ChildItem *.txt | file-rename -Template '{date}-{001}-{name}' -Apply");
                break;
            case "file-organize":
                WriteObject("  例：Get-ChildItem -File | file-organize -By category -Apply   # 按分类移动");
                WriteObject("      Get-ChildItem -File | file-organize -By ext -Copy -Apply # 按扩展名复制");
                break;
            case "file-dedup":
                WriteObject("  例：file-dedup -Recurse                       # 只列出重复项");
                WriteObject("      file-dedup -Recurse -Quarantine -Apply    # 移入 _duplicates 隔离区");
                break;
            case "file-pack":
                WriteObject("  例：file-pack . -Apply                       # 打包当前目录为 zip");
                WriteObject("      file-pack -ByFolder -Apply               # 每个子目录分别打包");
                WriteObject("      file-pack . -Format 7z -Password 123456 -Apply        # 7z 加密（需要 7z）");
                WriteObject("      file-pack . -Format 7z -VolumeSize 100m -Apply         # 100MB 分卷（需要 7z）");
                break;
            case "file-unpack":
                WriteObject("  例：find *.zip | file-unpack -Apply           # 解压到当前目录\\<归档名>\\");
                WriteObject("      file-unpack archive.7z -OutDir extracted -Apply");
                break;
            case "img-crop":
                WriteObject("  例：img-crop photos -Geometry 800x600+100+50        # 预览");
                WriteObject("      find *.png | img-crop -Geometry 800x600 -Apply  # 执行 → _cropped/");
                break;
            case "img-rotate":
                WriteObject("  例：find *.jpg | img-rotate -Angle 90 -Apply   # 执行 → _rotated/");
                break;
            case "img-join":
                WriteObject("  例：Get-ChildItem page*.png | img-join -Direction vertical -Apply");
                WriteObject("      find *.png | img-join -Direction horizontal -OutFile banner.png -Apply");
                break;
            case "img-removebg":
                WriteObject("  例：find logo.png | img-removebg -Color white -Fuzz 15 -Apply   # 透明 PNG → _removedbg/");
                break;
        }
    }

    private void ShowFindHelp()
    {
        WriteObject(string.Empty);
        WriteObject("【find 用法（本地搜索，兼容 Lertaro 语法子集）】");
        WriteObject("  find <查询> [-Path <根目录>] [-Depth 6] [-First 100] [-Files|-Folders] [-All]");
        WriteObject("  默认跳过常见大目录（AppData、Windows、Program Files、ProgramData、node_modules、.git、.vs、.vscode、bin、obj、packages、Tencent Files 等）以保持速度；加 -All 连这些一起搜");
        WriteObject("  搜索中按 Ctrl+C 可取消；只需要按名字快速找文件时优先用 file-search <关键字>（fd 引擎，更快）");
        WriteObject("  按上次结果的序号直接操作：open 1（打开）  reveal 1（定位）  pick 1（取出真实 FileSystemInfo，可继续管道）");
        WriteObject("  也可单步执行：find <查询> -Open [-Index 2]    find <查询> -Reveal [-Index 2]");
        WriteObject("  管道：find <查询> | Select-Object -First 1 | open    find <查询> | Select-Object -First 1 | reveal");
        WriteObject("  默认模糊跳跃匹配：ltro → Lertaro.exe；vsc → Visual Studio Code.lnk");
        WriteObject("  !term 排除 · 'term 精确子串 · ^term 前缀 · term$ 后缀 · ^term$ 完全匹配 · a | b 或（空格=与）");
        WriteObject("  'term' 词边界精确；引号或 \\空格 表示含空格短语；d: 限定盘符；含 \\ 或 / 时按全路径匹配");
        WriteObject("  二次过滤：:@doc|img|video|audio|zip|app 分类，:.pdf 扩展名，:M- 修改时间倒序，:S- 大小倒序，:F 只看目录，:-F 只看文件");
        WriteObject("  例：find ^IMG !.png$ 2024        find report :@doc,M-        find log :S-");
        WriteObject("  lertaro <关键字>  真正调起 Lertaro 快速搜索窗口（lertaro://search/...）");
    }

    private void ShowAiHelp()
    {
        WriteObject(string.Empty);
        WriteObject("【ai 用法】");
        WriteObject("  ai \"<提示词>\" [-As <类型>] [-Schema <json文件>] [-Input <对象>] [-System <指令>] [-Model <模型>] [-Explain]");
        WriteObject("  -As @{ Name='string'; Score='int' }   生成带类型的对象（属性可直接 .Name 访问）");
        WriteObject("  -As 'json'                            任意 JSON → PSCustomObject");
        WriteObject("  -As 'string' / 'string[]' / [int]     文本 / 数组 / CLR 类型");
        WriteObject("  管道输入：Get-ChildItem | ai \"总结\" -As @{ Summary='string' }");
        WriteObject("  每个管道对象调用一次；结果显示为属性表，可继续 Where-Object / Sort-Object");
        WriteObject("  提供者配置：%APPDATA%\\TerCmd\\config.json 的 ai 节点（默认 mock，离线可用）");
    }

    private void ShowParameters(CommandInfo command)
    {
        Dictionary<string, ParameterMetadata>? parameters;
        try
        {
            parameters = command.Parameters;
        }
        catch
        {
            return;
        }

        if (parameters is null || parameters.Count == 0)
        {
            return;
        }

        var rows = new List<PSObject>();
        foreach (var parameter in parameters
                     .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var meta = parameter.Value;
            if (CommonParameterNames.Contains(parameter.Key, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var attribute = meta.Attributes.OfType<ParameterAttribute>().FirstOrDefault();
            if (attribute is null)
            {
                continue;
            }

            var row = NewRow("TerCmd.HelpParameter");
            row.Properties.Add(new PSNoteProperty("参数", parameter.Key));
            row.Properties.Add(new PSNoteProperty("类型", FriendlyTypeName(meta.ParameterType)));
            row.Properties.Add(new PSNoteProperty("必填", attribute.Mandatory ? "是" : string.Empty));
            row.Properties.Add(new PSNoteProperty("位置", attribute.Position >= 0 ? attribute.Position.ToString() : string.Empty));
            rows.Add(row);
        }

        if (rows.Count > 0)
        {
            WriteObject(string.Empty);
            WriteObject("【参数】");
            WriteObject(rows, enumerateCollection: true);
        }
    }

    private static PSObject NewRow(string typeName)
    {
        var row = new PSObject();
        row.TypeNames.Insert(0, typeName);
        return row;
    }

    private static string DescribeType(CommandInfo command) => command.CommandType switch
    {
        CommandTypes.Alias => "别名（Alias）",
        CommandTypes.Function => "函数（Function）",
        CommandTypes.Filter => "筛选器（Filter）",
        CommandTypes.Cmdlet => "Cmdlet",
        CommandTypes.ExternalScript => "脚本（.ps1）",
        CommandTypes.Application => "外部程序",
        CommandTypes.Script => "脚本块",
        CommandTypes.Configuration => "配置",
        _ => "未知",
    };

    private static string FriendlyTypeName(Type? type)
    {
        if (type is null)
        {
            return string.Empty;
        }

        if (type == typeof(string))
        {
            return "string";
        }

        if (type == typeof(int))
        {
            return "int";
        }

        if (type == typeof(long))
        {
            return "long";
        }

        if (type == typeof(double))
        {
            return "double";
        }

        if (type == typeof(bool))
        {
            return "bool";
        }

        if (type == typeof(SwitchParameter))
        {
            return "switch";
        }

        if (type == typeof(object))
        {
            return "object";
        }

        if (type.IsArray)
        {
            return FriendlyTypeName(type.GetElementType()) + "[]";
        }

        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            var name = type.Name.Split('`')[0];
            var arguments = string.Join(", ", type.GetGenericArguments().Select(FriendlyTypeName));
            return $"{name}<{arguments}>";
        }

        return type.Name;
    }
}
