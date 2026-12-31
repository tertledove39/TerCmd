using System.Globalization;
using System.Management.Automation;
using System.Text;
using System.Text.RegularExpressions;

namespace TerCmd.Host.Cmdlets;

/// <summary>
/// File search compatible with the Lertaro search syntax subset:
/// fuzzy jump matching (default), ! exclude, ' exact, ^ prefix, $ suffix, ^...$ exact name,
/// | OR (AND binds tighter), quoted phrases, drive/path prefixes, and query filters
/// :@category, :.ext, :[SCMA] sort, :F / :-F type filter, :?wildcard, ::path.
/// </summary>
[Cmdlet(VerbsCommon.Find, "TerCmdItem")]
[Alias("lfind")]
[OutputType(typeof(object))]
public sealed class FindTerCmdItemCommand : PSCmdlet
{
    private static readonly Dictionary<string, string[]> Categories = new(StringComparer.OrdinalIgnoreCase)
    {        ["doc"] = [".txt", ".md", ".log", ".doc", ".docx", ".rtf", ".odt", ".pdf", ".xls", ".xlsx", ".csv", ".ods", ".ppt", ".pptx", ".odp", ".epub", ".mobi", ".one", ".vsdx", ".vsd", ".wps", ".et", ".dps", ".tex", ".ini", ".conf"],
        ["img"] = [".jpg", ".jpeg", ".png", ".jfif", ".gif", ".bmp", ".webp", ".svg", ".ico", ".tif", ".tiff", ".heic", ".heif", ".avif", ".raw", ".psd", ".ai", ".jxl"],
        ["video"] = [".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".mpg", ".mpeg", ".ts", ".m2ts", ".mts", ".3gp", ".rmvb", ".rm", ".vob", ".ogv"],
        ["audio"] = [".mp3", ".wav", ".flac", ".aac", ".ogg", ".oga", ".m4a", ".wma", ".ape", ".opus", ".aiff", ".mid", ".midi", ".dsf", ".dff"],
        ["zip"] = [".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso", ".wim", ".esd"],
        ["app"] = [".exe", ".url", ".appref-ms", ".msi", ".msix", ".appx", ".bat", ".cmd", ".com"],
    };

    /// <summary>Large / noisy directories skipped by default; -All includes them.</summary>
    private static readonly HashSet<string> DefaultSkipDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "AppData", "$Recycle.Bin", "System Volume Information", "Windows", "ProgramData",
        "Program Files", "Program Files (x86)", "PerfLogs", "Recovery", "MSOCache",
        "node_modules", ".git", ".vs", ".nuget", ".dotnet", ".vscode", ".cache", ".gradle", ".m2",
        "bin", "obj", "packages", "__pycache__", "site-packages", ".venv", "venv", "Tencent Files",
    };

    private volatile bool _stopped;

    protected override void StopProcessing()
    {
        _stopped = true;
        base.StopProcessing();
    }

    [Parameter(Position = 0, Mandatory = true, ValueFromRemainingArguments = true, HelpMessage = "Lertaro 风格查询")]
    public string[] Query { get; set; } = [];

    [Parameter]
    public string? Path { get; set; }

    [Parameter]
    public int Depth { get; set; } = 6;

    [Parameter]
    public int First { get; set; } = 100;

    [Parameter]
    public SwitchParameter Files { get; set; }

    [Parameter]
    public SwitchParameter Folders { get; set; }

    [Parameter]
    public SwitchParameter All { get; set; }

    /// <summary>Open the matched item with its default application.</summary>
    [Parameter]
    public SwitchParameter Open { get; set; }

    /// <summary>Reveal the matched item in File Explorer.</summary>
    [Parameter]
    public SwitchParameter Reveal { get; set; }

    /// <summary>Which result to open/reveal (1-based, default first).</summary>
    [Parameter]
    public int Index { get; set; } = 1;

    protected override void EndProcessing()
    {
        var rawQuery = string.Join(' ', Query);
        var parsed = ParsedQuery.Parse(rawQuery);
        if (parsed.Groups.Count == 0 && parsed.Excludes.Count == 0 && parsed.AllowedExtensions.Count == 0 &&
            parsed.PathMode.Length == 0 && parsed.DriveRoot.Length == 0)
        {
            WriteError(new ErrorRecord(new ArgumentException("查询为空。"), "EmptyQuery", ErrorCategory.InvalidArgument, rawQuery));
            return;
        }

        var root = ResolveRoot(parsed);
        if (!Directory.Exists(root))
        {
            WriteError(new ErrorRecord(new DirectoryNotFoundException($"搜索根目录不存在：{root}"), "PathNotFound", ErrorCategory.ObjectNotFound, root));
            return;
        }

        var scanned = 0;
        var includeSkipped = All.IsPresent;
        IEnumerable<FileSystemInfo> Enumerate()
        {
            var queue = new Queue<(DirectoryInfo Dir, int Depth)>();
            queue.Enqueue((new DirectoryInfo(root), 0));
            while (queue.Count > 0)
            {
                if (_stopped || Stopping)
                {
                    yield break;
                }

                var (directory, depth) = queue.Dequeue();
                IEnumerable<FileSystemInfo> entries;
                try
                {
                    entries = directory.EnumerateFileSystemInfos();
                }
                catch
                {
                    continue;
                }

                foreach (var entry in entries)
                {
                    if (_stopped || Stopping)
                    {
                        yield break;
                    }

                    scanned++;
                    if (scanned > 60000)
                    {
                        yield break;
                    }

                    yield return entry;

                    if (depth + 1 >= Math.Max(1, Depth))
                    {
                        continue;
                    }

                    if (entry is DirectoryInfo childDir &&
                        (childDir.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) == 0 &&
                        (includeSkipped || !DefaultSkipDirectories.Contains(childDir.Name)))
                    {
                        queue.Enqueue((childDir, depth + 1));
                    }
                }
            }
        }

        var matches = new List<Match>();
        try
        {
            foreach (var info in Enumerate())
            {
                if (_stopped || Stopping)
                {
                    return;
                }

                var name = info.Name;
                var entry = info.FullName;
                var isDirectory = info is DirectoryInfo;
                if (Files.IsPresent && isDirectory)
                {
                    continue;
                }

                if (Folders.IsPresent && !isDirectory)
                {
                    continue;
                }

                if (parsed.OnlyDirectories is { } onlyDirectory && isDirectory != onlyDirectory)
                {
                    continue;
                }

                var extension = isDirectory ? string.Empty : info.Extension;
                if (parsed.AllowedExtensions.Count > 0 &&
                    !parsed.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (parsed.Excludes.Any(exclude => name.Contains(exclude, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (parsed.Wildcard is { Length: > 0 } wildcard && !WildcardMatch(name, wildcard))
                {
                    continue;
                }

                if (parsed.PathFuzzy is { Length: > 0 } pathFuzzy &&
                    !FuzzyMatch(entry.ToLowerInvariant(), pathFuzzy.ToLowerInvariant(), out _))
                {
                    continue;
                }

                if (parsed.PathMode.Length > 0 &&
                    !entry.Contains(parsed.PathMode, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var score = 0;
                if (parsed.Groups.Count > 0)
                {
                    var matched = false;
                    foreach (var group in parsed.Groups)
                    {
                        var total = 0;
                        var ok = true;
                        foreach (var term in group)
                        {
                            if (!TryMatch(name, term, out var termScore))
                            {
                                ok = false;
                                break;
                            }

                            total += termScore;
                        }

                        if (ok)
                        {
                            matched = true;
                            score += total;
                            break;
                        }
                    }

                    if (!matched)
                    {
                        continue;
                    }
                }

                matches.Add(new Match(info, entry, name, isDirectory, score));
            }
        }
        catch (Exception ex)
        {
            WriteError(new ErrorRecord(ex, "SearchFailed", ErrorCategory.NotSpecified, root));
            return;
        }

        var ordered = parsed.Sort(matches).Take(Math.Max(1, First)).ToList();

        if ((Open.IsPresent || Reveal.IsPresent) && ordered.Count > 0)
        {
            if (Index < 1 || Index > ordered.Count)
            {
                WriteError(new ErrorRecord(
                    new ArgumentOutOfRangeException(nameof(Index), $"序号 {Index} 超出范围（共 {ordered.Count} 项）。"),
                    "IndexOutOfRange",
                    ErrorCategory.InvalidArgument,
                    Index));
            }
            else
            {
                var target = ordered[Index - 1];
                try
                {
                    if (Open.IsPresent)
                    {
                        if (System.IO.Directory.Exists(target.Path))
                        {
                            // A folder "opens" by entering it in the terminal (no Explorer launch needed).
                            SessionState.Path.SetLocation(target.Path);
                            WriteObject($"\u001b[36m已进入目录：\u001b[0m{target.Path}");
                        }
                        else
                        {
                            TerCmdShell.OpenFile(target.Path);
                            WriteObject($"\u001b[36m已打开：\u001b[0m{target.Path}");
                        }
                    }
                    else
                    {
                        if (TerCmdShell.TryRevealInExplorer(target.Path))
                        {
                            WriteObject($"\u001b[36m已在资源管理器中定位：\u001b[0m{target.Path}");
                        }
                        else
                        {
                            var directory = System.IO.Directory.Exists(target.Path)
                                ? target.Path
                                : System.IO.Path.GetDirectoryName(target.Path);
                            if (!string.IsNullOrEmpty(directory) && System.IO.Directory.Exists(directory))
                            {
                                SessionState.Path.SetLocation(directory);
                                WriteWarning($"无法在资源管理器中显示，已进入目录：{directory}");
                            }
                            else
                            {
                                throw new InvalidOperationException($"无法在资源管理器中定位：{target.Path}");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    WriteError(new ErrorRecord(ex, "OpenFailed", ErrorCategory.NotSpecified, target.Path));
                }
            }
        }

        var cached = new List<PSObject>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var match = ordered[i];
            var file = match.Info as FileInfo;
            var row = new PSObject();
            row.TypeNames.Insert(0, "TerCmd.FindResult");
            row.Properties.Add(new PSNoteProperty("序号", i + 1));
            row.Properties.Add(new PSNoteProperty("名称", match.Name));
            row.Properties.Add(new PSNoteProperty("路径", match.Path));
            row.Properties.Add(new PSNoteProperty("类型", match.IsDirectory ? "目录" : "文件"));
            row.Properties.Add(new PSNoteProperty("大小", match.IsDirectory ? string.Empty : FormatSize(file?.Length ?? 0)));
            row.Properties.Add(new PSNoteProperty("修改时间", match.Info.LastWriteTime.ToString("yyyy/MM/dd HH:mm", CultureInfo.CurrentCulture)));
            // Hidden by TerCmd's renderer but used by `Invoke-Item` / `Get-Item` / `open` / `reveal` binding.
            row.Properties.Add(new PSNoteProperty("PSPath", match.Path));
            cached.Add(row);
            WriteObject(row);
        }

        SessionState.PSVariable.Set("global:__tercmd_lastFind", cached.ToArray());

        WriteVerbose($"扫描 {scanned} 项，命中 {matches.Count} 项，根目录 {root}");
        if (matches.Count == 0)
        {
            WriteObject($"\u001b[90m没有匹配项（扫描 {scanned} 项，根目录 {root}）\u001b[0m");
        }
        else if (!Open.IsPresent && !Reveal.IsPresent)
        {
            var sessionId = SessionState.PSVariable.GetValue(TerCmdRuntime.SessionVariableName) as string;
            if (TerCmdRuntime.Get(sessionId) is { } context)
            {
                context.FlushPending?.Invoke();
                context.Emit(new TerCmd.Contracts.Render.TextOp(
                    $"\u001b[90m已缓存 {ordered.Count} 项：可直接 open <序号> / reveal <序号> / pick <序号>（如 open 1 或 pick 1 | Get-Content）\u001b[0m\n"));
            }
        }
    }

    private string ResolveRoot(ParsedQuery parsed)
    {
        if (!string.IsNullOrWhiteSpace(parsed.DriveRoot))
        {
            return parsed.DriveRoot;
        }

        if (!string.IsNullOrWhiteSpace(Path))
        {
            return SessionState.Path.GetUnresolvedProviderPathFromPSPath(Path);
        }

        return SessionState.Path.CurrentFileSystemLocation.Path;
    }

    private static bool TryMatch(string name, Term term, out int score)
    {
        score = 0;
        var text = term.Text;
        if (text.Length == 0)
        {
            return true;
        }

        var upper = name.ToUpperInvariant();
        var needle = text.ToUpperInvariant();

        if (term.ExactName)
        {
            if (upper == needle)
            {
                score = -1000;
                return true;
            }

            return false;
        }

        if (term.Prefix && term.Suffix)
        {
            if (upper == needle)
            {
                score = -900;
                return true;
            }

            return false;
        }

        if (term.Prefix)
        {
            if (!upper.StartsWith(needle, StringComparison.Ordinal))
            {
                return false;
            }

            score -= 500;
            return true;
        }

        if (term.Suffix)
        {
            if (!upper.EndsWith(needle, StringComparison.Ordinal))
            {
                return false;
            }

            score -= 400;
            return true;
        }

        if (term.Exact)
        {
            var index = upper.IndexOf(needle, StringComparison.Ordinal);
            if (index < 0)
            {
                return false;
            }

            if (term.WordBoundary && !IsWordBoundary(name, index, needle.Length))
            {
                return false;
            }

            score -= 200 - Math.Min(index, 150);
            return true;
        }

        return FuzzyMatch(upper, needle, out score);
    }

    private static bool IsWordBoundary(string name, int index, int length)
    {
        var before = index == 0 || !char.IsLetterOrDigit(name[index - 1]);
        var after = index + length >= name.Length || !char.IsLetterOrDigit(name[index + length]);
        return before && after;
    }

    private static bool FuzzyMatch(string haystack, string needle, out int score)
    {
        score = 0;
        var position = 0;
        var first = -1;
        var gaps = 0;
        foreach (var c in needle)
        {
            var found = haystack.IndexOf(c, position);
            if (found < 0)
            {
                return false;
            }

            if (first < 0)
            {
                first = found;
            }
            else
            {
                gaps += found - position;
            }

            position = found + 1;
        }

        score = -(first * 2 + gaps);
        return true;
    }

    private static bool WildcardMatch(string name, string pattern)
    {
        foreach (var candidate in pattern.Split('|', ';'))
        {
            var regex = "^" + Regex.Escape(candidate).Replace("\\?", ".").Replace("\\*", ".*") + "$";
            if (Regex.IsMatch(name, regex, RegexOptions.IgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes}" : $"{size:0.##} {units[unit]}";
    }

    private sealed record Match(FileSystemInfo Info, string Path, string Name, bool IsDirectory, int Score);

    private sealed record Term(bool Exact, bool Prefix, bool Suffix, bool WordBoundary, bool ExactName, string Text);

    private sealed class ParsedQuery
    {
        public List<List<Term>> Groups { get; } = [];
        public List<string> Excludes { get; } = [];
        public List<string> AllowedExtensions { get; } = [];
        public string PathMode { get; private set; } = string.Empty;
        public string DriveRoot { get; private set; } = string.Empty;
        public string? Wildcard { get; private set; }
        public string? PathFuzzy { get; private set; }
        public bool? OnlyDirectories { get; private set; }
        public string? SortKey { get; private set; }
        public bool SortDescending { get; private set; }

        public IEnumerable<Match> Sort(IEnumerable<Match> matches)
        {
            var list = matches.ToList();
            if (SortKey is null)
            {
                return list.OrderByDescending(match => match.Score);
            }

            Func<Match, IComparable> key = SortKey switch
            {
                "S" => match => Safe(() => match.Info is FileInfo file ? file.Length : 0L),
                "C" => match => Safe(() => match.Info.CreationTime),
                "A" => match => Safe(() => match.Info.LastAccessTime),
                _ => match => Safe(() => match.Info.LastWriteTime),
            };

            return SortDescending ? list.OrderByDescending(key) : list.OrderBy(key);
        }

        private static IComparable Safe(Func<IComparable> factory)
        {
            try
            {
                return factory();
            }
            catch
            {
                return 0L;
            }
        }

        public static ParsedQuery Parse(string raw)
        {
            var result = new ParsedQuery();
            var current = new List<Term>();
            foreach (var token in Tokenize(raw))
            {
                if (token == "|")
                {
                    if (current.Count > 0)
                    {
                        result.Groups.Add(current);
                        current = [];
                    }

                    continue;
                }

                if (token.StartsWith(':'))
                {
                    result.ApplyQueryToken(token);
                    continue;
                }

                // Convenience: "*.pdf" / "*.png" behaves like the Lertaro extension filter ":.pdf" / ":.png".
                if (token.Length > 2 && token.StartsWith("*.", StringComparison.Ordinal)
                    && token[2..].All(ch => char.IsLetterOrDigit(ch)))
                {
                    result.AllowedExtensions.Add("." + token[2..].ToLowerInvariant());
                    continue;
                }

                if (token.Contains('\\') || token.Contains('/'))
                {
                    result.PathMode = token.Replace('/', '\\');
                    continue;
                }

                if (token.Length >= 2 && token[1] == ':' && char.IsLetter(token[0]))
                {
                    result.DriveRoot = char.ToUpperInvariant(token[0]) + ":\\";
                    var rest = token.Length > 2 ? token[2..] : string.Empty;
                    if (rest.Length > 0)
                    {
                        current.Add(ParsePlainTerm(rest));
                    }

                    continue;
                }

                if (token.StartsWith('!'))
                {
                    result.Excludes.Add(token[1..]);
                    continue;
                }

                current.Add(ParsePlainTerm(token));
            }

            if (current.Count > 0)
            {
                result.Groups.Add(current);
            }

            return result;
        }

        private static Term ParsePlainTerm(string token)
        {
            if (token.Length > 2 && token.StartsWith('^') && token.EndsWith('$'))
            {
                return new Term(false, true, true, false, false, token[1..^1]);
            }

            if (token.StartsWith('^') && token.Length > 1)
            {
                return new Term(false, true, false, false, false, token[1..]);
            }

            if (token.EndsWith('$') && token.Length > 1)
            {
                return new Term(false, false, true, false, false, token[..^1]);
            }

            if (token.StartsWith('\''))
            {
                var wordBoundary = token.Length > 2 && token.EndsWith('\'');
                var text = wordBoundary ? token[1..^1] : token[1..];
                return new Term(true, false, false, wordBoundary, false, text);
            }

            return new Term(false, false, false, false, false, token);
        }

        private void ApplyQueryToken(string token)
        {
            foreach (var part in token[1..].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.StartsWith('@'))
                {
                    foreach (var name in part[1..].Split('|', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (Categories.TryGetValue(name, out var extensions))
                        {
                            AllowedExtensions.AddRange(extensions);
                        }
                    }

                    continue;
                }

                if (part.StartsWith('.'))
                {
                    AllowedExtensions.Add(part);
                    continue;
                }

                if (part.StartsWith('?'))
                {
                    Wildcard = part[1..];
                    continue;
                }

                if (part.StartsWith(':'))
                {
                    PathFuzzy = part[1..];
                    continue;
                }

                if (part is "-F" or "F-")
                {
                    OnlyDirectories = false;
                    continue;
                }

                if (part == "F")
                {
                    OnlyDirectories = true;
                    continue;
                }

                if (part.Length >= 1 && "SCMA".Contains(part[0]))
                {
                    SortKey = part[0].ToString();
                    SortDescending = part.Contains('-');
                }
            }
        }

        private static List<string> Tokenize(string raw)
        {
            var tokens = new List<string>();
            var builder = new StringBuilder();
            var inQuote = false;

            for (var i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                if (c == '\\' && i + 1 < raw.Length && raw[i + 1] == ' ')
                {
                    builder.Append(' ');
                    i++;
                    continue;
                }

                if (c == '\'')
                {
                    inQuote = !inQuote;
                    builder.Append(c);
                    continue;
                }

                if (!inQuote && char.IsWhiteSpace(c))
                {
                    if (builder.Length > 0)
                    {
                        tokens.Add(builder.ToString());
                        builder.Clear();
                    }

                    continue;
                }

                builder.Append(c);
            }

            if (builder.Length > 0)
            {
                tokens.Add(builder.ToString());
            }

            return tokens;
        }
    }
}
