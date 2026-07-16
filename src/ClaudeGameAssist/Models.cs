namespace ClaudeGameAssist;

public class ChatMessage
{
    public bool IsUser { get; set; }
    public bool IsError { get; set; }
    public string Text { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;
}

public class AppSettings
{
    public string ClaudePath { get; set; } = "claude";
    public string Model { get; set; } = "";
    public string Hotkey { get; set; } = "Ctrl+Alt+Space";
    public bool ControllerChordEnabled { get; set; } = true;
    public string ControllerChord { get; set; } = "Back+RB";
    public bool TtsEnabled { get; set; } = true;
    public bool AutoScreenshotOnOpen { get; set; } = true;
    public string AllowedTools { get; set; } = "Read,WebSearch,WebFetch";
    public int TimeoutSeconds { get; set; } = 180;
    public string ExtraArgs { get; set; } = "";
}

public record ClaudeResult(bool Success, string Text, string? SessionId, string? Error);
