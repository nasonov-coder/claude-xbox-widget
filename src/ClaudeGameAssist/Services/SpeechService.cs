using System.IO;
using System.Media;
using System.Text.RegularExpressions;
using Windows.Foundation;
using Windows.Media.SpeechRecognition;
using Windows.Media.SpeechSynthesis;

namespace ClaudeGameAssist;

/// <summary>
/// Voice input/output using the speech stack built into Windows (the same engine
/// family as Windows dictation) — nothing extra to install, no Whisper.
/// Requires Settings > Privacy &amp; security > Speech > "Online speech recognition".
/// </summary>
public class SpeechService
{
    public const int PrivacyHResult = unchecked((int)0x80045509);

    public event Action<string>? HypothesisGenerated;

    private SpeechRecognizer? _recognizer;
    private IAsyncOperation<SpeechRecognitionResult>? _pendingRecognition;
    private SpeechSynthesizer? _synth;
    private SoundPlayer? _player;
    private MemoryStream? _playerStream;

    public bool IsListening { get; private set; }

    private async Task<SpeechRecognizer> GetRecognizerAsync()
    {
        if (_recognizer != null) return _recognizer;

        var recognizer = new SpeechRecognizer();
        recognizer.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
        recognizer.Timeouts.EndSilenceTimeout = TimeSpan.FromSeconds(1.2);

        // No constraints added -> free-text dictation grammar.
        var compilation = await recognizer.CompileConstraintsAsync();
        if (compilation.Status != SpeechRecognitionResultStatus.Success)
            throw new InvalidOperationException("Speech recognizer failed to initialize: " + compilation.Status);

        recognizer.HypothesisGenerated += (s, e) => HypothesisGenerated?.Invoke(e.Hypothesis.Text);
        _recognizer = recognizer;
        return recognizer;
    }

    /// <summary>Listens for one utterance. Returns the text, or null if nothing usable was heard.</summary>
    public async Task<string?> ListenOnceAsync()
    {
        if (IsListening) return null;
        IsListening = true;
        try
        {
            var recognizer = await GetRecognizerAsync();
            _pendingRecognition = recognizer.RecognizeAsync();
            var result = await _pendingRecognition;

            if (result.Status == SpeechRecognitionResultStatus.Success &&
                result.Confidence != SpeechRecognitionConfidence.Rejected &&
                !string.IsNullOrWhiteSpace(result.Text))
            {
                return result.Text;
            }
            return null;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
        finally
        {
            _pendingRecognition = null;
            IsListening = false;
        }
    }

    public void CancelListening()
    {
        try { _pendingRecognition?.Cancel(); } catch { }
    }

    public async Task SpeakAsync(string text)
    {
        StopSpeaking();
        string clean = CleanForSpeech(text);
        if (string.IsNullOrWhiteSpace(clean)) return;

        _synth ??= new SpeechSynthesizer();
        var winrtStream = await _synth.SynthesizeTextToStreamAsync(clean);

        var ms = new MemoryStream();
        using (var s = winrtStream.AsStreamForRead())
            await s.CopyToAsync(ms);
        ms.Position = 0;

        _playerStream = ms;
        _player = new SoundPlayer(ms);
        _player.Play();
    }

    public void StopSpeaking()
    {
        try { _player?.Stop(); } catch { }
        _player = null;
        _playerStream?.Dispose();
        _playerStream = null;
    }

    public static string CleanForSpeech(string text)
    {
        string t = Regex.Replace(text, "```.*?```", " code omitted. ", RegexOptions.Singleline);
        t = Regex.Replace(t, @"\[([^\]]+)\]\([^)]*\)", "$1");   // markdown links -> text
        t = Regex.Replace(t, "[*_#`>|]", " ");
        t = Regex.Replace(t, @"\s+", " ").Trim();
        if (t.Length > 1500) t = t[..1500];
        return t;
    }
}
