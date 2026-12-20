using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// Plays a bracket's sound as the game would (Dillon 12-17 03:42 UTC: "being able to configure the sound that happens for the brackets too is important"): the
/// game's own 16 alert sounds and its ten voice lines out of its sound bank, or a sound file (his own, or one of FilterBlade's: FilterSounds), through the game's own sound library (fmod.dll). Nothing is
/// changed in the game's folder: the library is copied to the app's cache and loaded from there, so a Steam update is never held up, and the bank is read shared.
/// A check run plays to FMOD's silent output.
/// </summary>
public static class AlertSounds
{
    const int OpenMemory = 0x800, Compressed = 0x200, NoSound = 2;

    static readonly Lock Gate = new();
    static nint _system, _bank, _file;
    static GCHandle _bankBytes;
    static Dictionary<int, nint> _numbers = [];
    static nint _channel;

    /// <summary>The sound files in the filter folder the game can play for a drop.</summary>
    public static IReadOnlyList<string> Files(string folder)
    {
        try
        {
            return !Directory.Exists(folder) ? [] : Directory.EnumerateFiles(folder).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".mp3" or ".wav" or ".ogg")
                .Select(f => Path.GetFileName(f)!).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Plays a filter's sound line ("6 300", "\"mirror.mp3\" 300"), stopping the last one; null, or why it could not.</summary>
    public static Task<string?> PlayAsync(string? line, string folder, string? gameFolder, bool silent) => Task.Run(() =>
    {
        var (number, file, volume) = FilterStyles.ReadSound(line);
        if (number == null && file == null) return null;
        try
        {
            lock (Gate)
            {
                if (_system == 0 && Open(gameFolder, silent) is { } problem) return problem;
                if (_channel != 0) F<OnOne>("FMOD_Channel_Stop")(_channel);
                _channel = 0;
                if (_file != 0) F<OnOne>("FMOD_Sound_Release")(_file);
                _file = 0;
                nint sound;
                if (file != null)
                {
                    if (FilterSounds.PathOf(folder, file) is not { } path) return $"\"{file}\" is not in the filter folder, so the game cannot play it either.";
                    var name = Marshal.StringToCoTaskMemUTF8(path);
                    try { Must(F<CreateSound>("FMOD_System_CreateSound")(_system, name, 0, null, out sound), $"open {file}"); }
                    finally { Marshal.FreeCoTaskMem(name); }
                    _file = sound;
                }
                else if (!_numbers.TryGetValue(number!.Value, out sound)) return $"The game has no {FilterStyles.SoundName(number.Value)}.";
                Must(F<PlaySound>("FMOD_System_PlaySound")(_system, sound, 0, 1, out _channel), "play");
                // 300 is the filter language's loudest.
                F<SetVolume>("FMOD_Channel_SetVolume")(_channel, Math.Clamp(volume / 300f, 0, 1));
                F<OnTwo>("FMOD_Channel_SetPaused")(_channel, 0);
                F<OnOne>("FMOD_System_Update")(_system);
                Log.Detail($"Loot filter: played {file ?? FilterStyles.SoundName(number!.Value)} at {volume}{(silent ? " (a check run: no output)" : "")}");
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            Log.Error("Loot filter", "a sound was not played", ex);
            return "The sound could not be played: " + ex.Message;
        }
    });

    /// <summary>Loads the game's sound library and its filter sounds.</summary>
    static string? Open(string? game, bool silent)
    {
        if (game == null) return "The game's folder was not found, so its sounds cannot be played here.";
        var (dll, bank) = (Path.Combine(game, "fmod.dll"), Path.Combine(game, "FMOD", "Desktop", "Four_ItemFilter.bank"));
        if (!File.Exists(dll) || !File.Exists(bank)) return "The game's sound files were not found.";
        // "2.3.11 (build 158528)": each part stands in the version number as written, 0x00020311.
        var version = FileVersionInfo.GetVersionInfo(dll).FileVersion ?? "";
        var parts = version.Split(' ')[0].Split('.');
        if (parts.Length < 3) throw new InvalidOperationException($"the game's sound library has no version ({version})");
        var header = Convert.ToUInt32(parts[0], 16) << 16 | Convert.ToUInt32(parts[1], 16) << 8 | Convert.ToUInt32(parts[2], 16);
        var copy = Paths.EnsureParent(Paths.Data("cache", "sound", $"fmod-{string.Join('.', parts)}.dll"));
        if (!File.Exists(copy) || new FileInfo(copy).Length != new FileInfo(dll).Length) File.Copy(dll, copy, overwrite: true);
        _library = NativeLibrary.Load(copy);
        Must(F<Create>("FMOD_System_Create")(out var system, header), "start");
        if (silent) Must(F<OnTwo>("FMOD_System_SetOutput")(system, NoSound), "go silent");
        Must(F<Init>("FMOD_System_Init")(system, 8, 0, 0), "start");
        byte[] bytes;
        using (var s = new FileStream(bank, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bytes = new byte[s.Length];
            s.ReadExactly(bytes);
        }
        var at = bytes.AsSpan().IndexOf("FSB5"u8);
        if (at < 0) throw new InvalidOperationException("the game's filter sounds were not found in its sound bank");
        _bankBytes = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        var info = new byte[256];
        BitConverter.TryWriteBytes(info.AsSpan(0), 224);
        BitConverter.TryWriteBytes(info.AsSpan(4), bytes.Length - at);
        Must(F<CreateSound>("FMOD_System_CreateSound")(system, _bankBytes.AddrOfPinnedObject() + at, OpenMemory | Compressed, info, out _bank), "read the game's sounds");
        Must(F<GetInt>("FMOD_Sound_GetNumSubSounds")(_bank, out var count), "count the game's sounds");
        var found = new Dictionary<int, nint>();
        var name = new byte[256];
        for (var i = 0; i < count; i++)
        {
            if (F<GetSub>("FMOD_Sound_GetSubSound")(_bank, i, out var sub) != 0 || F<GetName>("FMOD_Sound_GetName")(sub, name, name.Length) != 0) continue;
            var text = Encoding.UTF8.GetString(name, 0, Math.Max(0, Array.IndexOf(name, (byte)0)));
            if (text.StartsWith("AlertSound_", StringComparison.Ordinal) && int.TryParse(text[11..], out var n)) found.TryAdd(n, sub);
            else if (FilterStyles.Voices.FirstOrDefault(v => v.InBank == text) is { } voice) found.TryAdd(voice.Number, sub);
        }
        _numbers = found;
        _system = system;
        Log.Info($"Loot filter: the game's alert sounds are read ({string.Join(", ", found.Keys.Order())}; its sound library {version})");
        return null;
    }

    static nint _library;

    static T F<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_library, name));
    static void Must(int result, string what) { if (result != 0) throw new InvalidOperationException($"the sound library could not {what} (code {result})"); }

    delegate int Create(out nint system, uint version);
    delegate int Init(nint system, int channels, uint flags, nint driver);
    delegate int CreateSound(nint system, nint nameOrData, uint mode, byte[]? info, out nint sound);
    delegate int PlaySound(nint system, nint sound, nint group, int paused, out nint channel);
    delegate int SetVolume(nint channel, float volume);
    delegate int OnOne(nint on);
    delegate int OnTwo(nint on, int value);
    delegate int GetInt(nint on, out int n);
    delegate int GetSub(nint sound, int index, out nint sub);
    delegate int GetName(nint sound, byte[] name, int length);
}
