using NAudio.Wave;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// The mic (NAudio's WaveIn - WaveInEvent before NAudio 3 - the chosen device, 16 kHz mono 16-bit - Whisper's own format, converted by Windows),
/// recorded into memory while the agent listens. Dillon 12-06 17:51 UTC: "You'd also need like hotkey settings and a default mic setting." Nothing is written to disk.
/// THREADS: Start / Stop on any one thread; NAudio's buffers come on its own thread, where <see cref="Ended"/> is raised.
/// </summary>
public sealed class AgentMic : IDisposable
{
    public const int SampleRate = 16000;

    readonly object _gate = new();
    readonly List<float> _samples = [];
    WaveIn? _in;
    SpeechEnd? _end;
    bool _endedRaised;

    /// <summary>Raised once when listening should end by itself (silence after speech, nothing said, or the longest a question can be): its reason.</summary>
    public event Action<string>? Ended;

    /// <summary>
    /// The recording devices Windows lists, by name (Windows' own list keeps each name to 31 characters) - for the Settings page's mic row. The first is not
    /// "the default": "" in AgentSettings.MicDevice is.
    /// </summary>
    public static IReadOnlyList<string> Devices()
    {
        var list = new List<string>();
        for (var i = 0; i < WaveIn.DeviceCount; i++) list.Add(WaveIn.GetCapabilities(i).ProductName);
        return list;
    }

    /// <summary>The device number for a name ("" or a name not found: -1, Windows' default device - the latter logged).</summary>
    static int DeviceNumber(string name)
    {
        if (name.Trim().Length == 0) return -1;
        var devices = Devices();
        for (var i = 0; i < devices.Count; i++)
            if (devices[i].Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) || name.Trim().StartsWith(devices[i], StringComparison.OrdinalIgnoreCase)) return i;
        Log.Warn($"Agent: the mic \"{name}\" is not connected; Windows' default mic is used.");
        return -1;
    }

    /// <summary>Starts recording from the device (by name; "" = Windows' default). Throws when Windows has no mic or refuses it (NAudio's MmException).</summary>
    public void Start(string device)
    {
        lock (_gate)
        {
            if (_in != null) return;
            _samples.Clear();
            _end = new SpeechEnd();
            _endedRaised = false;
            var input = new WaveIn
            {
                DeviceNumber = DeviceNumber(device),
                WaveFormat = new WaveFormat(SampleRate, 16, 1),
                BufferMilliseconds = 50,
            };
            input.DataAvailable += (_, a) => Add(a.Buffer, a.BytesRecorded);
            // The mic stopping by itself (a headset unplugged) ends listening, so the panel does not wait for a second press.
            input.RecordingStopped += (_, a) =>
            {
                if (a.Exception is not { } ex) return;
                Log.Error("agent", "the mic stopped", ex);
                RaiseEnded("the mic stopped");
            };
            _in = input;
            input.StartRecording();
        }
    }

    /// <summary>Stops recording; the samples heard (16 kHz mono, -1 to 1).</summary>
    public float[] Stop()
    {
        WaveIn? input;
        lock (_gate)
        {
            input = _in;
            _in = null;
        }
        if (input != null)
        {
            try { input.StopRecording(); } catch (Exception ex) { Log.Error("agent", "the mic did not stop cleanly", ex); }
            input.Dispose();
        }
        lock (_gate) return [.. _samples];
    }

    public void Dispose() => Stop();

    void Add(byte[] buffer, int bytes)
    {
        string? end = null;
        lock (_gate)
        {
            if (_in is null || _end is null) return;
            var start = _samples.Count;
            for (var i = 0; i + 1 < bytes; i += 2) _samples.Add(BitConverter.ToInt16(buffer, i) / 32768f);
            var reason = _end.Feed(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_samples)[start..]);
            if (reason != null && !_endedRaised)
            {
                _endedRaised = true;
                end = reason;
            }
        }
        if (end != null) Ended?.Invoke(end);
    }

    void RaiseEnded(string reason)
    {
        lock (_gate)
        {
            if (_endedRaised) return;
            _endedRaised = true;
        }
        Ended?.Invoke(reason);
    }
}

/// <summary>
/// When listening ends by itself: after his question, a silence; with nothing said, a few seconds; never longer than a question can be.
/// CLAUDE-CHOICE(mic-stop): listening ends on a second press of the hot mic key, or by itself after the silence below, or 8 s after the press when
/// nothing was said, or at the longest a question can be (60 s, below) | IMPLIES: the mic is never left open; press the key again to stop sooner.
/// T72, Dillon 12-07 16:4x UTC: "can we add like, I don't know, another like 4 seconds of perceived silence before we stop, like cut off the audio input,
/// because ... it's very tight at the moment in terms of like it cuts it off very quickly." The silence after speech: 1.5 s -> 5.5 s (his 4 s more); a
/// pause shorter than 5.5 s mid-sentence no longer ends the question; the closing silence is cut to about 0.5 s before Whisper reads
/// (TrimTrailingSilence). The longest question (Longest): 30 s -> 60 s, his 12-07 17:0x UTC "Can we make the limit 60 seconds?" - Whisper reads a
/// question over 30 s as two of its 30 s windows, one after the other, so such a read takes about twice as long.
/// His first press that failed (12-07 19:11 UTC; part H, VERIFIED): the mic ended 5.8 s in - 0.3 s of loud speech, then 5.5 s judged silent - because
/// speech was judged against a fixed level (0.012 RMS), and his quieter words after the first read as silence. The lead's mic-level-from-room:
/// CLAUDE-CHOICE(mic-level-from-room): speech is judged against the room's own noise, measured on the mic itself: the room's level is the quietest
/// 30 ms frame of the last 2 s (RoomWindow; never taken below 0.00025 RMS, about -72 dBFS, QuietestRoom, so a mic giving pure digital silence does not
/// make every sound speech), and a frame 3x louder than it (AboveRoom, about +10 dB) is speech; 150 ms of it counts as speaking. The 5.5 s of quiet is
/// counted back from the last frame louder than the level now, so a noise that starts after his words (a fan coming on) is judged quiet from its
/// start once the room's level has risen to it (within 2 s) | IMPLIES: a quiet word counts whatever the mic's gain, if it is about 10 dB over the
/// room (his pattern: the words 25 dB under his first one, in a quiet room, keep the mic open); a steady hum or fan of any loudness is the room, not
/// speech, so it never holds the mic open; sounds that come and go (keys typed, the game's sound through speakers, someone else talking) more than
/// 10 dB over the room count as speech and hold the mic open up to the 60 s limit or the key's second press; a talk with no gap of a single 30 ms
/// frame down to the room in 2 s raises the room's level toward the speech's own quiet parts, so its quietest syllables may stop counting (its loud
/// ones still do); the trim before Whisper reads uses the same level.
/// </summary>
public sealed class SpeechEnd
{
    const int Frame = AgentMic.SampleRate * 30 / 1000;
    const double FrameSeconds = Frame / (double)AgentMic.SampleRate;
    internal const double SilenceAfterSpeech = 5.5, NothingSaid = 8, Longest = 60, SpeechFor = 0.15;

    /// <summary>The room's level (mic-level-from-room): the quietest frame of the last RoomWindow seconds, never under QuietestRoom; speech is AboveRoom times it.</summary>
    internal const double RoomWindow = 2.0, QuietestRoom = 0.00025, AboveRoom = 3.0;

    static readonly int RoomFrames = (int)Math.Round(RoomWindow / FrameSeconds);
    static readonly int SilenceFrames = (int)Math.Ceiling(SilenceAfterSpeech / FrameSeconds - 1e-9);

    /// <summary>
    /// CLAUDE-CHOICE(trim-trailing-silence): before Whisper reads, the silence after the last loud frame is cut to 0.5 s (the same speech-level test as
    /// the mic's end: mic-level-from-room) | IMPLIES: the 5.5 s wait (T72) adds nothing to the read - Whisper reads his words and half a second after
    /// them; a last word quieter than the speech level (a trailing breath, a soft "uh") after the last loud frame's half second is cut with the silence.
    /// </summary>
    internal const double KeepAfterSpeech = 0.5;

    readonly List<float> _pending = [];
    readonly List<double> _levels = []; // each 30 ms frame's RMS since the start (at most 60 s: 2,000 frames)
    double _seconds, _loudRun;

    public bool HeardSpeech { get; private set; }

    /// <summary>Seconds from the start to the end of the last loud frame heard (0 when none) - loud against the room's level now.</summary>
    public double LastLoudEnd { get; private set; }

    /// <summary>The room's level now (RMS): speech is a frame <see cref="AboveRoom"/> times louder.</summary>
    public double RoomLevel { get; private set; }

    /// <summary>
    /// The samples with the silence after his last loud frame cut to <see cref="KeepAfterSpeech"/> (trim-trailing-silence), and the seconds cut. Samples in
    /// which no speech was heard are returned whole (Whisper then says nothing was said, as before).
    /// </summary>
    public static (float[] Samples, double CutSeconds) TrimTrailingSilence(float[] samples)
    {
        var end = new SpeechEnd();
        end.Feed(samples);
        if (!end.HeardSpeech) return (samples, 0);
        var keep = (int)Math.Min(samples.Length, Math.Ceiling((end.LastLoudEnd + KeepAfterSpeech) * AgentMic.SampleRate));
        return keep >= samples.Length ? (samples, 0) : (samples[..keep], (samples.Length - keep) / (double)AgentMic.SampleRate);
    }

    /// <summary>More samples: the reason listening should end now ("silence after speech", "nothing said", "the longest a question can be"), else null.</summary>
    public string? Feed(ReadOnlySpan<float> samples)
    {
        foreach (var s in samples) _pending.Add(s);
        string? reason = null;
        var at = 0;
        for (; at + Frame <= _pending.Count; at += Frame)
        {
            double sum = 0;
            for (var i = at; i < at + Frame; i++) sum += _pending[i] * (double)_pending[i];
            var rms = Math.Sqrt(sum / Frame);
            _levels.Add(rms);
            var n = _levels.Count;
            var room = double.MaxValue;
            for (var j = Math.Max(0, n - RoomFrames); j < n; j++) room = Math.Min(room, _levels[j]);
            RoomLevel = Math.Max(QuietestRoom, room);
            var speech = RoomLevel * AboveRoom;
            _seconds += FrameSeconds;
            if (rms > speech)
            {
                _loudRun += FrameSeconds;
                if (_loudRun >= SpeechFor) HeardSpeech = true;
            }
            else _loudRun = 0;
            // The quiet: the frames since the last one louder than the speech level now (judged again when the room's level rose).
            var quiet = 0;
            var k = n - 1;
            for (; k >= 0 && quiet < SilenceFrames && _levels[k] <= speech; k--) quiet++;
            if (k >= 0 && quiet < SilenceFrames) LastLoudEnd = (k + 1) * FrameSeconds;
            reason ??= HeardSpeech && quiet >= SilenceFrames ? "silence after speech"
                : !HeardSpeech && _seconds >= NothingSaid ? "nothing said"
                : _seconds >= Longest ? "the longest a question can be" : null;
        }
        _pending.RemoveRange(0, at);
        return reason;
    }
}
