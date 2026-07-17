using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ClaudeGameAssist;

public partial class MainWindow : Window
{
    private const int HotkeyId = 0xC1AD;
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly ObservableCollection<ChatMessage> _messages = new();
    private readonly ClaudeCliService _claude = new();
    private readonly SpeechService _speech = new();
    private readonly ControllerService _controller = new();
    private readonly DispatcherTimer _padTimer;
    private AppSettings _settings = Storage.LoadSettings();

    private IntPtr _lastGameWindow;
    private string? _pendingShot;
    private CancellationTokenSource? _sendCts;
    private bool _busy;
    private bool _reallyClose;

    public MainWindow()
    {
        InitializeComponent();
        ChatList.ItemsSource = _messages;

        var history = Storage.LoadHistory();
        _claude.SessionId = history.SessionId;
        foreach (var m in history.Messages) _messages.Add(m);

        _messages.CollectionChanged += (s, e) =>
        {
            UpdateSuggestionsVisibility();
            ChatScroll.ScrollToEnd();
        };
        UpdateSuggestionsVisibility();

        _speech.HypothesisGenerated += text =>
            Dispatcher.InvokeAsync(() => StatusText.Text = "🎤 " + text);

        _controller.ChordPressed += () => Dispatcher.InvokeAsync(ToggleOverlay);
        _controller.SetChord(_settings.ControllerChord);
        _padTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _padTimer.Tick += (s, e) =>
        {
            if (_settings.ControllerChordEnabled) _controller.Poll();
        };
        _padTimer.Start();

        if (_messages.Count == 0) AddGreeting();
    }

    /// <summary>Creates the native handle early so the global hotkey works before the first Show().</summary>
    public void InitializeHiddenHandle()
    {
        var helper = new WindowInteropHelper(this);
        helper.EnsureHandle();
        HwndSource.FromHwnd(helper.Handle)?.AddHook(WndProc);
        RegisterHotkeyFromSettings();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            ToggleOverlay();
            handled = true;
        }
        return IntPtr.Zero;
    }

    // ---------- overlay show / hide ----------

    public void ToggleOverlay()
    {
        if (IsVisible) HideOverlay();
        else ShowOverlay(_settings.AutoScreenshotOnOpen);
    }

    public void ShowOverlay(bool captureScreenshot)
    {
        if (!IsVisible)
        {
            var foreground = ScreenshotService.GetForegroundWindow();
            var helper = new WindowInteropHelper(this);
            if (foreground != IntPtr.Zero && foreground != helper.Handle)
                _lastGameWindow = foreground;

            if (captureScreenshot)
            {
                var shot = ScreenshotService.Capture(_lastGameWindow);
                if (shot != null) SetPendingShot(shot);
            }
        }

        var workArea = SystemParameters.WorkArea;
        Height = Math.Min(760, workArea.Height - 16);
        Left = workArea.Right - Width - 6;
        Top = workArea.Top + (workArea.Height - Height) / 2;

        Show();
        Activate();
        InputBox.Focus();

        RootBorder.Opacity = 0;
        var slideTransform = new TranslateTransform(40, 0);
        RootBorder.RenderTransform = slideTransform;
        RootBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        slideTransform.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    public void HideOverlay()
    {
        _speech.CancelListening();
        Hide();
    }

    public void ShowOverlaySettings()
    {
        ShowOverlay(false);
        OpenSettings();
    }

    public void ForceClose()
    {
        _reallyClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_reallyClose)
        {
            e.Cancel = true;
            HideOverlay();
            return;
        }
        var helper = new WindowInteropHelper(this);
        UnregisterHotKey(helper.Handle, HotkeyId);
        base.OnClosing(e);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => HideOverlay();

    // ---------- chat ----------

    private void AddGreeting()
    {
        _messages.Add(new ChatMessage
        {
            IsUser = false,
            Text = $"Hey! I'm Claude — your in-game assist. 🎮\n\n" +
                   $"Press {_settings.Hotkey} (or {_settings.ControllerChord} on a controller) to open or hide me any time. " +
                   $"When the 🖼 screenshot chip is showing, I can see your screen — ask about a boss, a puzzle, a build, an error, anything.\n\n" +
                   $"Tap 🎤 to just talk instead of typing.",
        });
    }

    private void UpdateSuggestionsVisibility()
    {
        SuggestionsPanel.Visibility = _messages.Count <= 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.IsKeyDown(Key.LeftShift) && !Keyboard.IsKeyDown(Key.RightShift))
        {
            e.Handled = true;
            _ = SendCurrentAsync(fromVoice: false);
        }
        else if (e.Key == Key.Escape)
        {
            HideOverlay();
        }
    }

    private void SendButton_Click(object sender, RoutedEventArgs e) => _ = SendCurrentAsync(false);

    private async void Suggestion_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var button = (Button)sender;
        string content = (string)button.Content;
        int i = 0;
        while (i < content.Length && !char.IsLetter(content[i])) i++;
        string text = content[i..];

        if ((string)button.Tag == "shot" && _pendingShot == null)
            await RetakeAsync();

        InputBox.Text = text;
        await SendCurrentAsync(fromVoice: false);
    }

    private async Task SendCurrentAsync(bool fromVoice)
    {
        if (_busy) return;
        string text = InputBox.Text.Trim();
        if (text.Length == 0) return;

        _speech.StopSpeaking();
        InputBox.Text = "";
        string? shot = _pendingShot;
        _pendingShot = null;
        ShotChip.Visibility = Visibility.Collapsed;

        _messages.Add(new ChatMessage { IsUser = true, Text = shot != null ? "🖼 " + text : text });

        SetBusy(true, "Thinking…");
        _sendCts = new CancellationTokenSource();
        ClaudeResult result;
        try
        {
            result = await _claude.SendAsync(_settings, text, shot, _sendCts.Token);
        }
        finally
        {
            SetBusy(false, "");
            _sendCts.Dispose();
            _sendCts = null;
        }

        if (result.Success)
        {
            _messages.Add(new ChatMessage { IsUser = false, Text = result.Text });
            if (fromVoice && _settings.TtsEnabled)
            {
                try { await _speech.SpeakAsync(result.Text); } catch { }
            }
        }
        else
        {
            _messages.Add(new ChatMessage { IsUser = false, IsError = true, Text = result.Error ?? "Something went wrong." });
        }
        SaveHistory();
    }

    private void SetBusy(bool busy, string status)
    {
        _busy = busy;
        StatusRow.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = status;
        SendButton.IsEnabled = !busy;
        MicButton.IsEnabled = !busy;
        ShotButton.IsEnabled = !busy;
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        _sendCts?.Cancel();
        _speech.CancelListening();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        _sendCts?.Cancel();
        _speech.CancelListening();
        _speech.StopSpeaking();
        _messages.Clear();
        _claude.SessionId = null;
        SaveHistory();
        AddGreeting();
    }

    private void SaveHistory()
    {
        Storage.SaveHistory(new Storage.HistoryFile
        {
            SessionId = _claude.SessionId,
            Messages = _messages.Where(m => !m.IsError).ToList(),
        });
    }

    // ---------- voice ----------

    private async void MicButton_Click(object sender, RoutedEventArgs e)
    {
        if (_speech.IsListening)
        {
            _speech.CancelListening();
            return;
        }
        if (_busy) return;

        _speech.StopSpeaking();
        StatusRow.Visibility = Visibility.Visible;
        StatusText.Text = "🎤 I'm listening…";
        MicButton.Foreground = Brushes.OrangeRed;
        try
        {
            string? text = await _speech.ListenOnceAsync();
            if (!string.IsNullOrWhiteSpace(text))
            {
                InputBox.Text = text;
                await SendCurrentAsync(fromVoice: true);
            }
        }
        catch (Exception ex)
        {
            string message = ex.HResult == SpeechService.PrivacyHResult
                ? "Voice input needs Windows online speech recognition. Turn it on under Settings > Privacy & security > Speech, then try again."
                : "Voice input failed: " + ex.Message;
            _messages.Add(new ChatMessage { IsUser = false, IsError = true, Text = message });
        }
        finally
        {
            MicButton.ClearValue(Control.ForegroundProperty);
            if (!_busy) StatusRow.Visibility = Visibility.Collapsed;
        }
    }

    // ---------- screenshots ----------

    private void SetPendingShot(string path)
    {
        _pendingShot = path;
        ShotChipText.Text = "🖼  Screenshot attached · " + System.IO.Path.GetFileName(path);
        ShotChip.Visibility = Visibility.Visible;
    }

    private void RemoveShot_Click(object sender, RoutedEventArgs e)
    {
        _pendingShot = null;
        ShotChip.Visibility = Visibility.Collapsed;
    }

    private async void RetakeShot_Click(object sender, RoutedEventArgs e) => await RetakeAsync();
    private async void ShotButton_Click(object sender, RoutedEventArgs e) => await RetakeAsync();

    /// <summary>Hides the widget briefly so the capture shows the game, not us.</summary>
    private async Task RetakeAsync()
    {
        bool wasVisible = IsVisible;
        if (wasVisible) Hide();
        await Task.Delay(280);
        var shot = ScreenshotService.Capture(_lastGameWindow);
        if (wasVisible)
        {
            Show();
            Activate();
            InputBox.Focus();
        }
        if (shot != null) SetPendingShot(shot);
    }

    // ---------- hotkey ----------

    private static bool TryParseHotkey(string text, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control": modifiers |= 0x2; break;
                case "alt": modifiers |= 0x1; break;
                case "shift": modifiers |= 0x4; break;
                case "win": modifiers |= 0x8; break;
                default:
                    string key = raw.ToUpperInvariant();
                    if (key == "SPACE") vk = 0x20;
                    else if (key.Length == 1 && key[0] is >= 'A' and <= 'Z') vk = key[0];
                    else if (key.Length == 1 && key[0] is >= '0' and <= '9') vk = key[0];
                    else if (key.Length >= 2 && key[0] == 'F' &&
                             int.TryParse(key[1..], out int f) && f is >= 1 and <= 24) vk = (uint)(0x70 + f - 1);
                    else return false;
                    break;
            }
        }
        return vk != 0;
    }

    private void RegisterHotkeyFromSettings()
    {
        var helper = new WindowInteropHelper(this);
        UnregisterHotKey(helper.Handle, HotkeyId);
        if (TryParseHotkey(_settings.Hotkey, out uint modifiers, out uint vk))
        {
            if (!RegisterHotKey(helper.Handle, HotkeyId, modifiers | MOD_NOREPEAT, vk))
            {
                _messages.Add(new ChatMessage
                {
                    IsUser = false,
                    IsError = true,
                    Text = $"Could not register hotkey {_settings.Hotkey} (already in use?). Pick another one in Settings.",
                });
            }
        }
    }

    // ---------- settings ----------

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void OpenSettings()
    {
        SetClaudePath.Text = _settings.ClaudePath;
        SetModel.Text = _settings.Model;
        SelectCombo(SetHotkey, _settings.Hotkey);
        SetChordEnabled.IsChecked = _settings.ControllerChordEnabled;
        SelectCombo(SetChord, _settings.ControllerChord);
        SetTts.IsChecked = _settings.TtsEnabled;
        SetAutoShot.IsChecked = _settings.AutoScreenshotOnOpen;
        SetTools.Text = _settings.AllowedTools;
        SetTimeout.Text = _settings.TimeoutSeconds.ToString();
        SetExtraArgs.Text = _settings.ExtraArgs;

        string cliState = ClaudeCliService.ResolveClaude(_settings.ClaudePath) is string path
            ? "Claude CLI: " + path
            : "Claude CLI: NOT FOUND — install Claude Code and run `claude` once in a terminal to sign in.";
        SetInfo.Text = cliState +
            "\nScreenshots folder: " + Storage.ScreenshotDir +
            "\nTip: on a handheld, map the chord or hotkey to a back button in Armoury Crate / Legion Space / Steam Input.";

        SettingsOverlay.Visibility = Visibility.Visible;
    }

    private static void SelectCombo(ComboBox box, string value)
    {
        foreach (var item in box.Items)
        {
            if (item is ComboBoxItem cbi && (string)cbi.Content == value)
            {
                box.SelectedItem = cbi;
                return;
            }
        }
        box.SelectedIndex = 0;
    }

    private void SettingsCancel_Click(object sender, RoutedEventArgs e) =>
        SettingsOverlay.Visibility = Visibility.Collapsed;

    private void SettingsSave_Click(object sender, RoutedEventArgs e)
    {
        _settings.ClaudePath = SetClaudePath.Text.Trim().Length == 0 ? "claude" : SetClaudePath.Text.Trim();
        _settings.Model = SetModel.Text.Trim();
        _settings.Hotkey = (SetHotkey.SelectedItem as ComboBoxItem)?.Content as string ?? "Ctrl+Alt+Space";
        _settings.ControllerChordEnabled = SetChordEnabled.IsChecked == true;
        _settings.ControllerChord = (SetChord.SelectedItem as ComboBoxItem)?.Content as string ?? "Back+RB";
        _settings.TtsEnabled = SetTts.IsChecked == true;
        _settings.AutoScreenshotOnOpen = SetAutoShot.IsChecked == true;
        _settings.AllowedTools = SetTools.Text.Trim();
        if (int.TryParse(SetTimeout.Text.Trim(), out int timeout) && timeout >= 30)
            _settings.TimeoutSeconds = timeout;
        _settings.ExtraArgs = SetExtraArgs.Text.Trim();

        Storage.SaveSettings(_settings);
        _controller.SetChord(_settings.ControllerChord);
        RegisterHotkeyFromSettings();
        SettingsOverlay.Visibility = Visibility.Collapsed;
    }
}
