using System.Text.Encodings.Web;
using System.Text.Json;

namespace TerCmd.Contracts.Config;

public static class ConfigFile
{
    public static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TerCmd");

    public static string FilePath => Path.Combine(DirectoryPath, "config.json");

    public static string HistoryPath => Path.Combine(DirectoryPath, "history.txt");

    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static TerCmdConfig Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                var fresh = new TerCmdConfig();
                Save(fresh);
                return fresh;
            }

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<TerCmdConfig>(json, Options) ?? new TerCmdConfig();
        }
        catch
        {
            return new TerCmdConfig();
        }
    }

    public static void Save(TerCmdConfig config)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(config, Options));
        }
        catch
        {
            // config persistence is best-effort
        }
    }
}
