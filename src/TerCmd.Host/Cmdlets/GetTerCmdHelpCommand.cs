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
        new("find / lfind", "Find-TerCmdItem", "Lertaro 语法搜索文件（模糊/!排除/'精确/^前缀/$后缀/|或）", "TerCmd 专属"),
        new("lertaro", "Open-Lertaro", "把关键字交给 Lertaro 快速搜索窗口", "TerCmd 专属"),
        new("clr / cls / clear", "Clear-TerCmd", "清空屏幕并打印终端标识横幅", "TerCmd 专属"),
        new("task<N>", "(前端命令)", "切换或新建任务（标签页），如 task2", "TerCmd 专属"),
        new("task-list / tasks", "(前端命令)", "列出所有任务及其终端编号、状态、目录", "TerCmd 专属"),
        new("task-close [N]", "(前端命令)", "关闭指定任务（默认当前），至少保留一个", "TerCmd 专属"),
        new("archive / arch", "(前端命令)", "列出历史记录存档；archive <文件名> 查看内容", "TerCmd 专属"),
        new("exit / quit", "(前端命令)", "退出 TerCmd（关闭窗口不会退出）", "TerCmd 专属"),

        new("ls / dir / gci", "Get-ChildItem", "列出文件与目录", "文件与目录"),
        new("cd / chdir", "Set-Location", "切换当前目录", "文件与目录"),
        new("pwd / gl", "Get-Location", "显示当前目录", "文件与目录"),
        new("cat / gc / type", "Get-Content", "读取文本文件内容", "文件与目录"),
        new("mkdir / md", "New-Item", "新建目录或文件", "文件与目录"),
        new("rm / del / rd", "Remove-Item", "删除文件或目录", "文件与目录"),
        new("cp / copy", "Copy-Item", "复制文件或目录", "文件与目录"),
        new("mv / move", "Move-Item", "移动或重命名", "文件与目录"),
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
        WriteObject("TerCmd 帮助 · 常用命令与别名解析");
        WriteObject("（PowerShell 语法完全可用；下表是常用别名 → 真实命令的解析结果）");

        foreach (var section in Catalog.GroupBy(entry => entry.Section))
        {
            WriteObject(string.Empty);
            WriteObject("【" + section.Key + "】");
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
        WriteObject("【管道示例】");
        WriteObject("  Get-ChildItem *.log | Where-Object Length -gt 1kb | Sort-Object Length -Descending | Select-Object -First 5");
        WriteObject("  Get-ChildItem | ai \"总结这个目录\" -As @{ Summary='string'; FileCount='int' }");
        WriteObject(string.Empty);
        WriteObject("【更多】");
        WriteObject("  help <命令>        查看该命令的解析与参数（例：help ls / help ai）");
        WriteObject("  Get-Alias          列出全部别名");
        WriteObject("  Get-Help <命令> -Examples   查看 PowerShell 官方示例");
    }

    private void ShowDetail(string name)
    {
        var command = SessionState.InvokeCommand.GetCommand(name, CommandTypes.All);
        if (command is null)
        {
            WriteError(new ErrorRecord(
                new CommandNotFoundException($"未找到命令 '{name}'。它可能是外部程序，或尚未安装。"),
                "CommandNotFound",
                ErrorCategory.ObjectNotFound,
                name));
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

        var catalogEntry = Catalog.FirstOrDefault(entry =>
            entry.Command.Split(" / ").Any(aliasName => aliasName.Trim().Equals(command.Name, StringComparison.OrdinalIgnoreCase)));
        if (catalogEntry is not null)
        {
            Add("说明", catalogEntry.Description);
        }

        WriteObject(string.Empty);
        WriteObject($"【{name} 的解析】");
        WriteObject(summary, enumerateCollection: true);

        if (resolved is CmdletInfo cmdletInfo)
        {
            ShowParameters(cmdletInfo);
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

        WriteObject(string.Empty);
        WriteObject($"提示：Get-Help {command.Name} -Examples 查看官方示例；Get-Alias {command.Name} 查看别名来源。");
    }

    private void ShowFindHelp()
    {
        WriteObject(string.Empty);
        WriteObject("【find 用法（Lertaro 语法兼容）】");
        WriteObject("  find <查询> [-Path <根目录>] [-Depth 6] [-First 100] [-Files|-Folders] [-All]");
        WriteObject("  find <查询> -Open [-Index 2]      直接打开第 N 个结果（默认第 1 个）");
        WriteObject("  find <查询> -Reveal [-Index 2]    在资源管理器中定位结果");
        WriteObject("  管道：find <查询> | open（打开）  find <查询> | reveal（定位）  find <查询> | Select-Object -First 1 | open");
        WriteObject("  默认模糊跳跃匹配：ltro → Lertaro.exe；vsc → Visual Studio Code.lnk");
        WriteObject("  !term 排除 · 'term 精确子串 · ^term 前缀 · term$ 后缀 · ^term$ 完全匹配 · a | b 或（空格=与）");
        WriteObject("  'term' 词边界精确；引号或 \\空格 表示含空格短语；d: 限定盘符；含 \\ 或 / 时按全路径匹配");
        WriteObject("  二次过滤：:@doc|img|video|audio|zip|app 分类，:.pdf 扩展名，:M- 修改时间倒序，:S- 大小倒序，:F 只看目录，:-F 只看文件");
        WriteObject("  例：find ^IMG !.png$ 2024        find report :@doc,M-        find log :S-");
        WriteObject("  lertaro <关键字>  把查询交给 Lertaro 的快速搜索窗口");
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

    private void ShowParameters(CmdletInfo cmdlet)
    {
        if (cmdlet.Parameters is null || cmdlet.Parameters.Count == 0)
        {
            return;
        }

        var rows = new List<PSObject>();
        foreach (var parameter in cmdlet.Parameters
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
