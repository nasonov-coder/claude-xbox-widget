using System.IO;
using System.Text.Json;

namespace ClaudeGameAssist;

public static class Storage
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeGameAssist");

    public static string ScreenshotDir { get; } = Path.Combine(DataDir, "screenshots");

    private static string SettingsPath => Path.Combine(DataDir, "settings.json");
    private static string HistoryPath => Path.Combine(DataDir, "history.json");

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static void EnsureDirs()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(ScreenshotDir);
    }

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public static void SaveSettings(AppSettings settings)
    {
        try
        {
            EnsureDirs();
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOpts));
        }
        catch { }
    }

    public class HistoryFile
    {
        public string? SessionId { get; set; }
        public List<ChatMessage> Messages { get; set; } = new();
    }

    public static HistoryFile LoadHistory()
    {
        try
        {
            if (File.Exists(HistoryPath))
                return JsonSerializer.Deserialize<HistoryFile>(File.ReadAllText(HistoryPath)) ?? new HistoryFile();
        }
        catch { }
        return new HistoryFile();
    }

    public static void SaveHistory(HistoryFile history)
    {
        try
        {
            EnsureDirs();
            if (history.Messages.Count > 200)
                history.Messages = history.Messages.Skip(history.Messages.Count - 200).ToList();
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(history, JsonOpts));
        }
        catch { }
    }

    public static void PruneScreenshots(int keep = 20)
    {
        try
        {
            var files = new DirectoryInfo(ScreenshotDir)
                .GetFiles("shot_*.png")
                .OrderByDescending(f => f.CreationTimeUtc)
                .Skip(keep);
            foreach (var f in files)
            {
                try { f.Delete(); } catch { }
            }
        }
        catch { }
    }
}
