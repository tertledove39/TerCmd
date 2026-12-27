using System.Collections;
using System.Globalization;
using System.Management.Automation;
using System.Text;
using TerCmd.Contracts.Render;

namespace TerCmd.Host.Pwsh;

/// <summary>Turns PowerShell output objects into render instructions (text or tables).</summary>
public static class ObjectRenderer
{
    private static readonly HashSet<string> HiddenProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "PSPath", "PSParentPath", "PSChildName", "PSDrive", "PSProvider", "PSIsContainer",
        "PSObject", "PSTypeName", "PSComputerName", "RunspaceId", "PSShowComputerName",
    };

    public static void RenderAll(IReadOnlyList<PSObject> objects, int maxRows, Action<RenderOp> emit)
    {
        var items = new List<PSObject>(objects.Count);
        foreach (var obj in objects)
        {
            if (obj is null || ReferenceEquals(obj.BaseObject, System.Management.Automation.Internal.AutomationNull.Value))
            {
                continue;
            }

            // Format-* / Out-String output objects are formatting instructions for the legacy
            // formatting engine; TerCmd renders objects itself, so they carry no useful data.
            if (IsFormatData(obj))
            {
                continue;
            }

            items.Add(obj);
        }

        if (items.Count == 0)
        {
            return;
        }

        var index = 0;
        while (index < items.Count)
        {
            if (IsPlainText(items[index]))
            {
                var builder = new StringBuilder();
                while (index < items.Count && IsPlainText(items[index]))
                {
                    builder.Append(FormatValue(items[index].BaseObject));
                    builder.Append('\n');
                    index++;
                }

                emit(new TextOp(builder.ToString()));
                continue;
            }

            var typeName = TypeNameOf(items[index]);
            var group = new List<PSObject>();
            while (index < items.Count && !IsPlainText(items[index]) && TypeNameOf(items[index]) == typeName)
            {
                group.Add(items[index]);
                index++;
            }

            RenderGroup(group, typeName, maxRows, emit);
        }
    }

    public static bool ShouldIgnore(PSObject? obj)
        => obj is null ||
           ReferenceEquals(obj.BaseObject, System.Management.Automation.Internal.AutomationNull.Value) ||
           IsFormatData(obj);

    public static bool TryFormatPlainText(PSObject obj, out string text)
    {
        if (!IsPlainText(obj))
        {
            text = string.Empty;
            return false;
        }

        text = obj.BaseObject switch
        {
            null => string.Empty,
            string raw => raw,
            _ => FormatValue(obj.BaseObject),
        };
        return true;
    }

    private static bool IsFormatData(PSObject obj)
    {
        foreach (var typeName in obj.TypeNames)
        {
            if (typeName.StartsWith("Microsoft.PowerShell.Commands.Internal.Format.", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPlainText(PSObject obj)
    {        var value = obj.BaseObject;
        return value switch
        {
            null => true,
            string => true,
            char => true,
            bool => true,
            byte or sbyte or short or ushort or int or uint or long or ulong => true,
            float or double or decimal => true,
            DateTime or DateTimeOffset or TimeSpan or Guid => true,
            Enum => true,
            _ => false,
        };
    }

    private static string TypeNameOf(PSObject obj)
    {
        if (obj.BaseObject is FileSystemInfo)
        {
            return "System.IO.FileSystemInfo";
        }

        var typeName = obj.TypeNames.Count > 0 ? obj.TypeNames[0] : obj.BaseObject?.GetType().FullName;
        return typeName ?? "object";
    }

    private static void RenderGroup(List<PSObject> group, string typeName, int maxRows, Action<RenderOp> emit)
    {
        if (group.Count == 0)
        {
            return;
        }

        var first = group[0].BaseObject;

        if (first is FileSystemInfo or DirectoryInfo or FileInfo)
        {
            RenderFileSystem(group, emit);
            return;
        }

        if (first is IDictionary)
        {
            RenderDictionary(group, emit);
            return;
        }

        var maxProperties = group.Count == 1 ? int.MaxValue : 10;
        var firstProperties = GetNonNullProperties(group[0], maxProperties);
        if (firstProperties.Count == 0)
        {
            var text = new StringBuilder();
            foreach (var item in group.Take(maxRows))
            {
                text.Append(item.BaseObject?.ToString() ?? string.Empty).Append('\n');
            }

            emit(new TextOp(text.ToString()));
            return;
        }

        if (group.Count == 1)
        {
            var rows = new List<IReadOnlyList<string>>(firstProperties.Count);
            foreach (var (name, value) in firstProperties)
            {
                rows.Add([name, FormatValue(value)]);
            }

            emit(new TableOp(["属性", "值"], rows, typeName));
            return;
        }

        var columns = firstProperties.Select(p => p.Name).ToList();
        var tableRows = new List<IReadOnlyList<string>>(Math.Min(group.Count, maxRows));

        var firstRow = new string[columns.Count];
        for (var i = 0; i < columns.Count; i++)
        {
            firstRow[i] = FormatValue(firstProperties[i].Value);
        }

        tableRows.Add(firstRow);

        foreach (var item in group.Skip(1).Take(Math.Max(0, maxRows - 1)))
        {
            var row = new string[columns.Count];
            for (var i = 0; i < columns.Count; i++)
            {
                row[i] = FormatValue(ReadProperty(item, columns[i]));
            }

            tableRows.Add(row);
        }

        emit(new TableOp(columns, tableRows, typeName));
        if (group.Count > maxRows)
        {
            emit(new TextOp(Ansi.Dim($"… 还有 {group.Count - maxRows} 项未显示（可用 | Select-Object -First / 导出到文件）") + "\n"));
        }
    }

    private static void RenderFileSystem(List<PSObject> group, Action<RenderOp> emit)
    {
        var columns = new List<string> { "模式", "最后写入时间", "长度", "名称" };
        var rows = new List<IReadOnlyList<string>>();
        foreach (var item in group)
        {
            var info = item.BaseObject as FileSystemInfo;
            var isDirectory = info is DirectoryInfo || (info is FileInfo file && file.Attributes.HasFlag(FileAttributes.Directory));
            var length = isDirectory ? string.Empty : FormatSize((info as FileInfo)?.Length ?? 0);
            var modified = info?.LastWriteTime.ToString("yyyy/MM/dd HH:mm", CultureInfo.CurrentCulture) ?? string.Empty;
            rows.Add([isDirectory ? "d----" : "-a---", modified, length, info?.Name ?? item.ToString() ?? string.Empty]);
        }

        emit(new TableOp(columns, rows));
    }

    private static void RenderDictionary(List<PSObject> group, Action<RenderOp> emit)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (var item in group)
        {
            if (item.BaseObject is not IDictionary dictionary)
            {
                continue;
            }

            foreach (DictionaryEntry entry in dictionary)
            {
                rows.Add([
                    Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty,
                    FormatValue(entry.Value),
                ]);
            }
        }

        emit(new TableOp(["名称", "值"], rows));
    }

    private static List<(string Name, object? Value)> GetNonNullProperties(PSObject obj, int maxCount)
    {
        var result = new List<(string Name, object? Value)>();
        foreach (var property in obj.Properties)
        {
            if (result.Count >= maxCount)
            {
                break;
            }

            if (!property.IsGettable || HiddenProperties.Contains(property.Name))
            {
                continue;
            }

            object? value;
            try
            {
                // Some properties (e.g. AliasInfo.HelpUri) run script blocks and throw when the
                // object is rendered outside a runspace; treat them as absent.
                value = property.Value;
                if (value is null)
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }

            result.Add((property.Name, value));
        }

        return result;
    }

    private static object? ReadProperty(PSObject obj, string name)
    {
        try
        {
            var property = obj.Properties[name];
            return property?.Value;
        }
        catch
        {
            return null;
        }
    }

    public static string FormatValue(object? value)
    {
        switch (value)
        {
            case null:
                return string.Empty;
            case string text:
                return Truncate(text, 120);
            case bool boolean:
                return boolean ? "True" : "False";
            case DateTime dateTime:
                return dateTime.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.CurrentCulture);
            case DateTimeOffset dateTimeOffset:
                return dateTimeOffset.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.CurrentCulture);
            case TimeSpan timeSpan:
                return timeSpan.ToString();
            case FileSystemInfo fileSystemInfo:
                return fileSystemInfo.Name;
            case Enum enumValue:
                return enumValue.ToString();
            case double or float or decimal:
                return Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;
            case IEnumerable enumerable:
            {
                var parts = new List<string>();
                foreach (var item in enumerable)
                {
                    parts.Add(item?.ToString() ?? string.Empty);
                    if (parts.Count >= 5)
                    {
                        break;
                    }
                }

                return Truncate(string.Join(", ", parts), 120);
            }
            case PSObject psObject:
                return FormatValue(psObject.BaseObject);
            default:
                return Truncate(value.ToString() ?? string.Empty, 120);
        }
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

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
