using System;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Mania.Common.Ai;
using NAudio.Wave;
using RetroMania.Core.Ai;

namespace RetroMania.App.Services;

/// <summary>Voice could not be used; the message is in words for the user.</summary>
public sealed class VoiceException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The Virtual Assistant's voice: hears a question from the microphone and reads an answer aloud, with
/// Windows' own speech (free, nothing leaves the PC) or the AI service's (OpenAI: better, costs a little,
/// and the recording is sent to it), as chosen in Settings.
/// </summary>
public sealed class VoiceService(AppServices services) : IDisposable
{
    private const int Rate = 16000;
    private object? _windowsVoice;
    private object? _player;
    private readonly object _gate = new();

    public VoiceMode Mode
    {
        get => Enum.TryParse<VoiceMode>(services.Db.GetSetting("assistant.voice"), out var mode) ? mode : VoiceMode.Off;
        set => services.Db.SetSetting("assistant.voice", value.ToString());
    }

    /// <summary>Whether answers are read aloud as well as shown.</summary>
    public bool SpeakAnswers
    {
        get => services.Db.GetSetting("assistant.voice.speak") != "false";
        set => services.Db.SetSetting("assistant.voice.speak", value ? "true" : "false");
    }

    /// <summary>The AI service's models for listening and speaking, and its voice; the usual ones unless typed over.</summary>
    public VoiceModels Models
    {
        get
        {
            string Or(string key, string usual) => services.Db.GetSetting(key) is { Length: > 0 } v ? v.Trim() : usual;
            var u = VoiceModels.Usual;
            return new VoiceModels(Or("assistant.voice.listenmodel", u.Listen), Or("assistant.voice.speakmodel", u.Speak), Or("assistant.voice.name", u.Voice));
        }
        set
        {
            var u = VoiceModels.Usual;
            services.Db.SetSetting("assistant.voice.listenmodel", value.Listen.Trim() == u.Listen ? "" : value.Listen.Trim());
            services.Db.SetSetting("assistant.voice.speakmodel", value.Speak.Trim() == u.Speak ? "" : value.Speak.Trim());
            services.Db.SetSetting("assistant.voice.name", value.Voice.Trim() == u.Voice ? "" : value.Voice.Trim());
        }
    }

    private OpenAiChat Chat() => services.AiChat(AiService.Find("openai")!);

    /// <summary>
    /// Listens for one question and returns its words; empty when nothing was said. Throws
    /// <see cref="VoiceException"/> or <see cref="AiChatException"/> in words for the user.
    /// </summary>
    public async Task<string> ListenAsync(CancellationToken ct)
    {
        StopSpeaking();
        switch (Mode)
        {
            case VoiceMode.Windows when OperatingSystem.IsWindows():
                return await Task.Run(() => OperatingSystem.IsWindows() ? ListenWithWindows(ct) : "", ct).ConfigureAwait(false);
            case VoiceMode.Ai when OperatingSystem.IsWindows():
                var recording = await RecordAsync(ct).ConfigureAwait(false);
                if (recording is null)
                    return "";
                AiUsage.Begin(AiUsage.Voice);
                return await Chat().TranscribeAsync(recording, Models.Listen, ct).ConfigureAwait(false);
            default:
                return "";
        }
    }

    [SupportedOSPlatform("windows")]
    private static string ListenWithWindows(CancellationToken ct)
    {
        try
        {
            using var engine = new System.Speech.Recognition.SpeechRecognitionEngine();
            engine.LoadGrammar(new System.Speech.Recognition.DictationGrammar());
            engine.SetInputToDefaultAudioDevice();
            engine.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
            engine.EndSilenceTimeout = TimeSpan.FromSeconds(1.2);
            using var stop = ct.Register(engine.RecognizeAsyncCancel);
            return engine.Recognize(TimeSpan.FromSeconds(20))?.Text?.Trim() ?? "";
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or PlatformNotSupportedException
                                      or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            throw new VoiceException("Windows couldn't listen. Check that a microphone is plugged in and allowed for desktop apps "
                + "(Windows Settings > Privacy & security > Microphone), and that speech recognition is installed for your language "
                + "(Windows Settings > Time & language > Speech).", e);
        }
    }

    /// <summary>Records from the microphone until the speaker pauses. Null when nothing was said.</summary>
    [SupportedOSPlatform("windows")]
    private static async Task<byte[]?> RecordAsync(CancellationToken ct)
    {
        var end = new SpeechEnd(Rate);
        var sound = new MemoryStream();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var mic = new WaveIn { WaveFormat = new WaveFormat(Rate, 16, 1), BufferMilliseconds = 100 };
            mic.DataAvailable += (_, e) =>
            {
                lock (sound)
                {
                    if (done.Task.IsCompleted)
                        return;
                    sound.Write(e.Buffer, 0, e.BytesRecorded);
                    if (end.Add(e.Buffer.AsSpan(0, e.BytesRecorded)))
                        done.TrySetResult();
                }
            };
            mic.RecordingStopped += (_, _) => done.TrySetResult();
            mic.StartRecording();
            using (ct.Register(() => done.TrySetCanceled(ct)))
            {
                try
                {
                    await done.Task.ConfigureAwait(false);
                }
                finally
                {
                    mic.StopRecording();
                }
            }
        }
        catch (Exception e) when (e is NAudio.MmException or InvalidOperationException)
        {
            throw new VoiceException("The microphone couldn't be used. Check that one is plugged in and allowed for desktop apps "
                + "(Windows Settings > Privacy & security > Microphone).", e);
        }
        lock (sound)
            return end.Heard ? SpeechEnd.Wav(sound.GetBuffer().AsSpan(0, (int)sound.Length), Rate) : null;
    }

    /// <summary>Reads words aloud, when answers are to be spoken. Failures are silent: the words are on screen anyway.</summary>
    public async Task SpeakAsync(string words, CancellationToken ct = default)
    {
        if (Mode == VoiceMode.Off || !SpeakAnswers || string.IsNullOrWhiteSpace(words))
            return;
        StopSpeaking();
        words = SpeechEnd.ForSpeaking(words);
        try
        {
            if (!OperatingSystem.IsWindows())
                return;
            if (Mode == VoiceMode.Windows)
            {
                SpeakWithWindows(words);
                return;
            }
            AiUsage.Begin(AiUsage.Voice);
            var wav = await Chat().SpeechAsync(words, Models.Speak, Models.Voice, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            Play(wav);
        }
        catch (Exception e) when (e is AiChatException or NAudio.MmException or InvalidOperationException or FormatException
                                      or OperationCanceledException or PlatformNotSupportedException or System.Runtime.InteropServices.COMException)
        {
        }
    }

    [SupportedOSPlatform("windows")]
    private void Play(byte[] wav)
    {
        var reader = new WaveFileReader(new MemoryStream(wav));
        var player = new WaveOut();
        player.PlaybackStopped += (_, _) =>
        {
            reader.Dispose();
            player.Dispose();
        };
        player.Init(reader);
        lock (_gate)
            _player = player;
        player.Play();
    }

    [SupportedOSPlatform("windows")]
    private void SpeakWithWindows(string words)
    {
        lock (_gate)
        {
            if (_windowsVoice is not System.Speech.Synthesis.SpeechSynthesizer voice)
            {
                voice = new System.Speech.Synthesis.SpeechSynthesizer();
                voice.SetOutputToDefaultAudioDevice();
                _windowsVoice = voice;
            }
            voice.SpeakAsync(words);
        }
    }

    /// <summary>Stops whatever is being read aloud.</summary>
    public void StopSpeaking()
    {
        lock (_gate)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    (_windowsVoice as System.Speech.Synthesis.SpeechSynthesizer)?.SpeakAsyncCancelAll();
                    (_player as WaveOut)?.Stop();
                }
            }
            catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException or NAudio.MmException)
            {
            }
            _player = null;
        }
    }

    public void Dispose()
    {
        StopSpeaking();
        if (OperatingSystem.IsWindows())
            (_windowsVoice as IDisposable)?.Dispose();
    }
}
