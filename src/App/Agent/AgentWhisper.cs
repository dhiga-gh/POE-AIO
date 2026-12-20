using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Whisper.net;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// Speech to text on his PC: Whisper (whisper.cpp through Whisper.net, on the CPU) with the ggml-small.en model. Dillon 12-06 17:50 UTC, T21 (b): "I like
/// T21B." The model is fetched once, on the mic's first use, into the data folder (data/whisper) - his 17:59 UTC: "I'm going to package this up and give this
/// to one friend. So it just needs to be all one place."
/// THREADS: any; one transcription at a time (a lock), the model loaded once and let go when idle.
/// </summary>
public sealed class AgentWhisper : IDisposable
{
    /// <summary>A model the app knows: its file, where it is fetched from, its size in bytes and its SHA-256 (Hugging Face's own, read 12-06).</summary>
    public sealed record ModelInfo(string Name, string File, string Url, long Bytes, string Sha256);

    /// <summary>The approved model only (T22 (a)): ggml-small.en.bin, 487,614,201 bytes.</summary>
    public static readonly IReadOnlyList<ModelInfo> Models =
    [
        new("small.en", "ggml-small.en.bin", "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.en.bin", 487_614_201,
            "c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d"),
    ];

    /// <summary>
    /// CLAUDE-CHOICE(whisper-unload-idle): the model is let go 5 minutes after its last use and loaded again (from disk, about a second) at the next press
    /// | IMPLIES: the app holds Whisper's memory (measured in the check) only around a question, not all session.
    /// </summary>
    public static readonly TimeSpan UnloadAfter = TimeSpan.FromMinutes(5);

    readonly SemaphoreSlim _gate = new(1, 1);
    readonly Timer _idle;
    WhisperFactory? _factory;
    string? _loadedFile;

    public AgentWhisper() => _idle = new Timer(_ => Unload(), null, Timeout.Infinite, Timeout.Infinite);

    public static string Folder => Paths.Data("whisper");

    public static ModelInfo? Find(string name) => Models.FirstOrDefault(m => m.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The model's file when it is there whole (its size checked), else null. A part file a crash or a kill left beside a whole model is deleted.</summary>
    public static string? ModelFile(ModelInfo m)
    {
        var path = Path.Combine(Folder, m.File);
        if (!File.Exists(path) || new FileInfo(path).Length != m.Bytes) return null;
        try { File.Delete(path + ".part"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return path;
    }

    /// <summary>
    /// CLAUDE-CHOICE(model-fetch-stall): a fetch that gets no byte for 60 s is stopped (its part file deleted) and the panel says so | IMPLIES: a dropped
    /// connection ends the first press with an error instead of "Fetching ... NN%" for ever; the next press fetches from the start.
    /// </summary>
    public static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(60);

    /// <summary>How long the last load took, and the process's private memory before and after it (for the check).</summary>
    public (TimeSpan Load, long Before, long After)? LastLoad { get; private set; }

    /// <summary>
    /// The model's file, fetched first when it is not there: progress as (bytes so far, of all). Written to "&lt;file&gt;.part" and moved into place only
    /// when its size and SHA-256 are the known ones; a fetch that fails or is stopped deletes the part file, so no broken model is ever left.
    /// CLAUDE-CHOICE(model-check-once): the SHA-256 is checked when it is fetched; at each later use only the size | IMPLIES: a file damaged on disk after
    /// its fetch with its size unchanged would not be caught (Whisper would fail to load it, which is logged).
    /// </summary>
    public static async Task<string> EnsureModelAsync(ModelInfo m, IProgress<(long Done, long Of)>? progress, CancellationToken ct)
    {
        if (ModelFile(m) is { } ready) return ready;
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, m.File);
        var part = path + ".part";
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Log.Info($"Agent: fetching the speech model {m.File} ({m.Bytes / 1_000_000} MB, once) from {new Uri(m.Url).Host}.");
        var started = DateTime.UtcNow;
        try
        {
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(Net.Http.UserAgent);
            stall.CancelAfter(StallAfter);
            using var response = await http.GetAsync(m.Url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } length && length != m.Bytes)
                throw new InvalidDataException($"the server offers {length:N0} bytes, not the model's {m.Bytes:N0}");
            using var sha = SHA256.Create();
            await using (var from = await response.Content.ReadAsStreamAsync(stall.Token))
            await using (var to = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
            {
                var buffer = new byte[1 << 20];
                long done = 0, lastSaid = 0;
                int read;
                while (true)
                {
                    stall.CancelAfter(StallAfter);
                    read = await from.ReadAsync(buffer, stall.Token);
                    if (read == 0) break;
                    await to.WriteAsync(buffer.AsMemory(0, read), ct);
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    done += read;
                    if (done > m.Bytes) throw new InvalidDataException($"the download ran past the model's {m.Bytes:N0} bytes");
                    if (done - lastSaid >= 4_000_000 || done == m.Bytes) { progress?.Report((done, m.Bytes)); lastSaid = done; }
                }
                sha.TransformFinalBlock([], 0, 0);
                if (done != m.Bytes) throw new InvalidDataException($"the download stopped at {done:N0} of {m.Bytes:N0} bytes");
            }
            var hash = Convert.ToHexStringLower(sha.Hash!);
            if (!hash.Equals(m.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"the model's SHA-256 is {hash}, not the known {m.Sha256}");
            File.Move(part, path, overwrite: true);
            Log.Info($"Agent: the speech model is in place ({m.Bytes:N0} bytes, SHA-256 checked) after {(DateTime.UtcNow - started).TotalSeconds:0} s.");
            return path;
        }
        catch (Exception ex)
        {
            try { File.Delete(part); } catch (Exception dx) when (dx is IOException or UnauthorizedAccessException) { }
            if (ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                var stalled = new TimeoutException($"the speech model's download got no data for {StallAfter.TotalSeconds:0} s and was stopped; press again to fetch it again");
                Log.Error("agent", $"the speech model {m.File} was not fetched", stalled);
                throw stalled;
            }
            if (ex is not OperationCanceledException) Log.Error("agent", $"the speech model {m.File} was not fetched", ex);
            throw;
        }
    }

    /// <summary>
    /// The text of these samples (16 kHz mono), with a prompt of game words so names come out as the game writes them; "" when nothing was said.
    /// The threads: <see cref="Threads"/>; the priority while reading: <see cref="Raise"/>; the longest a read may take:
    /// <see cref="ReadLimit"/>. VERIFIED 12-06 in the check: with 8 threads and the full 30 s window on a PC already at 100%, the reading stood at 0% for 3
    /// minutes; 4 threads with the shorter window (whisper-audio-window) read it in 9-17 s on that PC. OMP_WAIT_POLICY=PASSIVE is set as well:
    /// HYPOTHESIS that it does nothing here (Whisper's OpenMP is MSVC's VCOMP140, whose documented variables do not include it) - the thread count and
    /// the window are what was measured.
    /// </summary>
    public async Task<string> TranscribeAsync(string modelFile, float[] samples, string prompt, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _idle.Change(Timeout.Infinite, Timeout.Infinite);
            if (_factory is null || _loadedFile != modelFile) Load(modelFile, "");
            var threads = ThreadsForCheck ?? Threads;
            var builder = _factory!.CreateBuilder().WithLanguage("en").WithThreads(threads)
                .WithAudioContextSize(AudioContext(samples.Length / (double)AgentMic.SampleRate));
            if (prompt.Length > 0) builder = builder.WithPrompt(prompt);
            await using var processor = builder.Build();
            var text = new StringBuilder();
            var cpuBefore = CpuTimes();
            var ownBefore = OwnCpu();
            var raised = Raise();
            var took = System.Diagnostics.Stopwatch.StartNew();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var readLimit = ReadLimitFor(samples.Length / (double)AgentMic.SampleRate);
            LastReadLimit = readLimit;
            limit.CancelAfter(readLimit);
            // Whisper.net stops the read at the limit (its abort callback) and throws; a read that ended by itself with words is kept even when the limit
            // came as it ended (the fresh check's F5) - only a read the limit broke off is reported as stopped, never as what was heard.
            var ended = false;
            string? brokeOff = null;
            try
            {
                await foreach (var segment in processor.ProcessAsync(samples, limit.Token)) text.Append(segment.Text);
                ended = true;
            }
            catch (Exception ex) when (limit.IsCancellationRequested && !ct.IsCancellationRequested) { brokeOff = ex.GetType().Name; }
            finally
            {
                Lower(raised);
                var busy = CpuBusy(cpuBefore, CpuTimes());
                var own = 100.0 * (OwnCpu() - ownBefore).TotalSeconds / Math.Max(0.001, took.Elapsed.TotalSeconds * Environment.ProcessorCount);
                LastRead = (threads, raised, busy, own, took.Elapsed);
                var stopped = !(limit.IsCancellationRequested && !ct.IsCancellationRequested) ? ""
                    : ended && text.Length > 0 ? " - the limit came as it ended; its words kept"
                    : $" - stopped at the limit ({brokeOff ?? "Whisper ended without words"})";
                Log.Detail($"Agent: Whisper read {samples.Length / (double)AgentMic.SampleRate:0.0} s of audio in {took.Elapsed.TotalSeconds:0.00} s{stopped} ({threads} threads, " +
                           $"{(raised ? "above normal priority" : "normal priority")}; the PC's processor {(busy is { } b ? $"{b:0}%" : "?")} busy over the read, " +
                           $"this app {own:0}% of it)");
            }
            if (limit.IsCancellationRequested && !ct.IsCancellationRequested && !(ended && text.Length > 0))
                throw new ReadTooLongException($"reading what you said took over {took.Elapsed.TotalSeconds:0} s and was stopped - the PC's processor is too busy " +
                                               "right now; press the hot mic key to ask again");
            return Clean(text.ToString());
        }
        finally
        {
            _idle.Change(UnloadAfter, Timeout.InfiniteTimeSpan);
            _gate.Release();
        }
    }

    /// <summary>The model read from disk into Whisper (under the gate); its time and the memory before and after kept in LastLoad and logged.</summary>
    void Load(string modelFile, string when)
    {
        _factory?.Dispose();
        _factory = null;
        var before = PrivateBytes();
        var t = System.Diagnostics.Stopwatch.StartNew();
        if (Environment.GetEnvironmentVariable("OMP_WAIT_POLICY") is null) Environment.SetEnvironmentVariable("OMP_WAIT_POLICY", "PASSIVE");
        _factory = WhisperFactory.FromPath(modelFile, new WhisperFactoryOptions { UseGpu = false });
        _loadedFile = modelFile;
        LastLoad = (t.Elapsed, before, PrivateBytes());
        Log.Detail($"Agent: Whisper loaded {Path.GetFileName(modelFile)} in {t.Elapsed.TotalSeconds:0.00} s{when} ({WhisperFactory.GetRuntimeInfo()})");
    }

    /// <summary>
    /// T71, Dillon 12-07 16:4x UTC: "My first one was a bit slow, so I wonder if we're just like not loading the library" (his log: the first press after
    /// the 09:34 start loaded the model in 53.9 s; 0.8-0.9 s the night before). The model loaded before his first press: AgentMode calls this at the
    /// app's start when the hot mic key is set (and when Settings sets one). On a thread-pool thread, so the window is never held up; a press meanwhile
    /// waits for the load (the gate) rather than loading it twice. A model already loaded, or not on disk yet (fetched at the first press, as before),
    /// is left as it is. Never throws (a failure is logged and the first press loads it as before).
    /// CLAUDE-CHOICE(whisper-preload-low-priority): the loading thread runs at below normal priority (set back after) | IMPLIES: on a busy PC the load
    /// gives way to the game and other programs, so it may take longer than a load at a press; it is done before his first question unless he asks
    /// within that time, when the press waits for the rest of it.
    /// CLAUDE-CHOICE(whisper-preload-held): a model loaded at the start is held until his first question (the 5-minute idle unload, whisper-unload-idle,
    /// counts from each question as before) | IMPLIES: from the start to his first question the app holds Whisper's memory (the check measures it) even
    /// when he never asks; after the first question it is let go 5 minutes after the last, as before.
    /// </summary>
    public Task PreloadAsync(string modelFile, CancellationToken ct) => Task.Run(async () =>
    {
        try
        {
            await _gate.WaitAsync(ct);
            try
            {
                if (_factory is not null && _loadedFile == modelFile) return;
                // The thread the load runs on (after the wait, which may have moved to another one), lowered for the load only.
                var thread = Thread.CurrentThread;
                var priority = thread.Priority;
                thread.Priority = ThreadPriority.BelowNormal;
                try
                {
                    Load(modelFile, " (at the app's start, in the background, before the first question)");
                    LoadedAtStart = true;
                }
                finally { thread.Priority = priority; }
            }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("agent", "the speech model was not loaded at the start (the first question loads it)", ex); }
    }, CancellationToken.None);

    /// <summary>True once a model was loaded by PreloadAsync (the check).</summary>
    public bool LoadedAtStart { get; private set; }

    /// <summary>Claude's check runs only: the model let go now (to time the start's load again).</summary>
    internal void UnloadForCheck() => Unload();

    /// <summary>
    /// The threads Whisper reads with.
    /// CLAUDE-CHOICE(whisper-threads): a quarter of the PC's logical cores, 2 to 4 (4 on his 16) - unchanged | IMPLIES: the game keeps most of the
    /// processor while a question is read. VERIFIED 12-07 on his PC (the agent check, the same 7.5 s WAV, his PC 85-100% busy with other programs, the game
    /// not running): at normal priority a read took 5-64 s with 4 threads and 7-45 s with 2 - this app got only 2-7% of the processor in the slow ones,
    /// Whisper's threads waiting their turn behind other programs' and then for each other after every step (OpenMP's barrier, VCOMP140); raised above
    /// normal (whisper-priority) it took 4.8-5.0 s with 4 threads and 6.4-7.7 s with 2, every time.
    /// </summary>
    public static int Threads => Math.Clamp(Environment.ProcessorCount / 4, 2, 4);

    /// <summary>A read stopped at <see cref="ReadLimit"/>; its message is said on the panel.</summary>
    public sealed class ReadTooLongException(string message) : TimeoutException(message);

    /// <summary>
    /// CLAUDE-CHOICE(whisper-read-limit): a read is stopped after 120 s and the panel says why (the PC's processor too busy; press again) | IMPLIES: a read
    /// never looks stuck for ever; on a PC so busy that 30 s of speech takes over 2 minutes the question is lost and asked again.
    /// </summary>
    public static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The read limit for a question this long. CLAUDE-CHOICE(whisper-read-limit-grows) (round 17 fix pass, F11, with the 60 s longest question): the
    /// larger of ReadLimit (120 s) and 4x the speech read (60 s of speech: 240 s) | IMPLIES: a long question on a busy PC is given time in proportion
    /// before it is stopped; a short one is still stopped at 120 s. In Claude's check runs POE2PT_AGENT_WHISPER_LIMIT stands in for the 120 s.
    /// </summary>
    internal static TimeSpan ReadLimitFor(double speechSeconds)
    {
        var floor = ReadLimitForCheck ?? ReadLimit;
        var scaled = TimeSpan.FromSeconds(4 * Math.Max(0, speechSeconds));
        return scaled > floor ? scaled : floor;
    }

    /// <summary>The limit the last read was given (the check).</summary>
    public TimeSpan? LastReadLimit { get; private set; }

    /// <summary>
    /// CLAUDE-CHOICE(whisper-priority): while Whisper reads, the app's process runs at above normal priority (back to normal when the read ends; never
    /// raised from a class he set himself other than normal) | IMPLIES: Whisper's 4 threads go before normal-priority work (builds, browsers, other
    /// programs) for the seconds of a read (about 5 s for 7.5 s of speech); the game, at normal priority, keeps the other 12 logical cores and gives way
    /// on 4 for those seconds; a game set above normal is not overtaken.
    /// </summary>
    static bool Raise()
    {
        if (NoRaiseForCheck) return false;
        try
        {
            using var p = System.Diagnostics.Process.GetCurrentProcess();
            if (p.PriorityClass != System.Diagnostics.ProcessPriorityClass.Normal) return false;
            p.PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal;
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    static void Lower(bool raised)
    {
        if (!raised) return;
        try
        {
            using var p = System.Diagnostics.Process.GetCurrentProcess();
            if (p.PriorityClass == System.Diagnostics.ProcessPriorityClass.AboveNormal) p.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("agent", "the app's priority was not set back to normal after a read", ex);
        }
    }

    /// <summary>The last read: its threads, whether the priority was raised, the PC's processor busy over it and this app's part of the PC's processor
    /// (percents of all its logical cores), and how long it took (the check, the log).</summary>
    public (int Threads, bool Raised, double? CpuBusy, double OwnCpu, TimeSpan Took)? LastRead { get; private set; }

    static TimeSpan OwnCpu()
    {
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        return p.TotalProcessorTime;
    }

    /// <summary>The whole PC's processor times (idle, kernel - idle included -, user), or null when Windows does not give them.</summary>
    static (long Idle, long Kernel, long User)? CpuTimes() =>
        GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel, user) : null;

    static double? CpuBusy((long Idle, long Kernel, long User)? a, (long Idle, long Kernel, long User)? b)
    {
        if (a is not { } x || b is not { } y) return null;
        var total = (y.Kernel - x.Kernel) + (y.User - x.User);
        return total <= 0 ? null : 100.0 * (total - (y.Idle - x.Idle)) / total;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    /// <summary>Claude's check runs only (TestMode, POE2PT_AGENT_WHISPER_THREADS): the threads Whisper reads with; null in the player's app.</summary>
    internal static int? ThreadsForCheck { get; set; }

    /// <summary>Claude's check runs only (TestMode, POE2PT_AGENT_WHISPER_PRIORITY=normal): the read left at normal priority, to compare; false in the player's app.</summary>
    internal static bool NoRaiseForCheck { get; set; }

    /// <summary>Claude's check runs only (TestMode, POE2PT_AGENT_WHISPER_LIMIT=&lt;seconds&gt;): a shorter read limit, to see it stop; null in the player's app.</summary>
    internal static TimeSpan? ReadLimitForCheck { get; set; }

    /// <summary>
    /// Whisper's audio window for a question this long, in its encoder's frames (50 a second; the model's full window is 1500, 30 s).
    /// CLAUDE-CHOICE(whisper-audio-window): the question's length plus 2 s, rounded up to 64 frames, at least 512 (about 10 s) - not the full 30 s window
    /// whisper.cpp reads by default | IMPLIES: a short question is read about 3x faster; Whisper is a little less sure of words in a window shorter than it
    /// was trained on (the check's text shows how it reads).
    /// </summary>
    internal static int AudioContext(double seconds) => Math.Clamp((int)Math.Ceiling((seconds + 2) * 50 / 64.0) * 64, 512, 1500);

    /// <summary>Whisper's marks for no speech ("[BLANK_AUDIO]", "(silence)") taken out; spaces tidied.</summary>
    static string Clean(string text)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(text, @"\[[^\]]*\]|\((?:silence|music|inaudible)[^)]*\)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim();
    }

    public static long PrivateBytes()
    {
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        return p.PrivateMemorySize64;
    }

    void Unload()
    {
        if (!_gate.Wait(0)) return;
        try
        {
            _factory?.Dispose();
            _factory = null;
            _loadedFile = null;
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        _idle.Dispose();
        Unload();
    }

    // ---- the prompt ----

    /// <summary>
    /// The prompt Whisper is given before his words, so the game's names come out spelled as the game writes them.
    /// CLAUDE-CHOICE(whisper-prompt): the app's own words (its pages and what he asks of the agent), the three paying currencies, the header's items (the set
    /// showing) and the campaign's zone names in act order, cut at 800 characters (Whisper reads about 224 tokens of prompt) | IMPLIES: names of the
    /// currencies he watches and the campaign's zones come out right; unique and gem names are not in it (there are hundreds - the agent's tools find them
    /// from a near spelling).
    /// </summary>
    public static string Prompt(Engine e) => Prompt(e, null);

    /// <summary>
    /// T87 (the fresh check's m3): his zone (its code from the game's log, AgentMode) and its act's zones go first, then the header's items, then
    /// every other campaign zone, until the 800 characters are full.
    /// CLAUDE-CHOICE(agent-whisper-hints-current-act): the zone he is in and every zone and town of its act come before the other names (the prompt's
    /// 800 characters hold 28 of the 91 campaign zones) | IMPLIES: the zones he is most likely to name are always in the speech model's hints; zones
    /// of later acts are hinted only when there is room; with no log read (the game not found, a check run) the order is as before.
    /// </summary>
    public static string Prompt(Engine e, string? areaCode)
    {
        const int Max = 800;
        var words = new List<string>
        {
            "Path of Exile 2 price tool.", "Price check, item search, price monitor, live search, stash tab, Compendium, campaign, crafting project,",
            "modifiers, uniques, skill gems, keywords, regex, skill tree, FilterBlade, Path of Building, PoE2DB.", "Divine Orb, Exalted Orb, Chaos Orb, divines, exalts.",
        };
        try
        {
            var areas = GameFiles.GameData.Current?.Areas ?? AgentTools.LoadedAreas;
            if (areas is not null && areaCode is not null && areas.Areas.FirstOrDefault(a => a.Id == areaCode) is { } here)
            {
                if (here.Name.Length > 0) words.Add(here.Name + ",");
                if (here.Act > 0)
                    foreach (var z in areas.Areas.Where(a => a.Campaign && !a.Hideout && a.Act == here.Act && a.Name.Length > 0).Select(a => a.Name).Distinct()) words.Add(z + ",");
            }
            foreach (var item in e.Header.Current.Items) words.Add(item + ",");
            if (areas is not null)
                foreach (var z in areas.Areas.Where(a => a.Campaign && !a.Town && !a.Hideout && a.Name.Length > 0).Select(a => a.Name).Distinct()) words.Add(z + ",");
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { }
        var sb = new StringBuilder();
        foreach (var w in words.Distinct())
        {
            if (sb.Length + w.Length + 1 > Max) break;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(w);
        }
        return sb.ToString().TrimEnd(',');
    }
}
