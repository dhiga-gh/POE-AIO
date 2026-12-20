using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.Campaign;

/// <summary>
/// T109, the points the game's quests gave the character being played (Dillon 12-10 06:1x: "if you are able to see like how many of the quest points
/// we have, let's go ahead and do that" / "they're not called quest points, they're called weapon set points"). The log has both rewards, as system
/// lines: "You have received 2 Passive Skill Points." and "You have received 2 Weapon Set Passive Skill Points." (VERIFIED in his Client.txt, counts
/// only). Each reward belongs to the character of the nearest level-up line before it (": NAME (CLASS) is now level N"); the character being played is
/// the one of the last level-up line.
/// The log is large (his: 246 MB), so it is read once from its end backwards in 1 MB pieces and stops at the character's "is now level 2" line (the
/// start of that character); after that only what the game added is read (<see cref="Update"/>). Never on the window's thread (the caller's job).
/// The character's name is kept to tell its lines from other characters' and is never logged or shown (the brief: "Never show or log the character name").
/// </summary>
public sealed record GameLogPoints
{
    /// <summary>The quest Passive Skill Points given to the character being played.</summary>
    public int PassivePoints { get; init; }
    /// <summary>The Weapon Set Passive Skill Points given to it.</summary>
    public int WeaponSetPoints { get; init; }
    /// <summary>The reward lines counted (each normally gives 2).</summary>
    public int PassiveLines { get; init; }
    public int WeaponSetLines { get; init; }
    /// <summary>The bracket of its last level-up line ("Witch", or an ascendancy's name); null when the log has no level-up line.</summary>
    public string? CharacterClass { get; init; }
    public int? Level { get; init; }
    /// <summary>The character's name - only to match its lines; NEVER logged, shown or written anywhere.</summary>
    internal string? Character { get; init; }
    /// <summary>The log's size read: everything before this byte (up to the end of the last whole line) is counted.</summary>
    public long ReadTo { get; init; }
    /// <summary>Bytes read for this result (a backward scan stops early; an update reads only the new end).</summary>
    public long BytesRead { get; init; }
    /// <summary>Whether a character was found (a level-up line exists).</summary>
    public bool Known => Character is not null;

    // The same pattern as GameLogParser's LevelUp (campaign mode's reader).
    static readonly Regex LevelUp = new(@"(?:^|\s): (?<name>[^\s():]+) \((?<cls>[^()]+)\) is now level (?<lvl>\d+)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    // CLAUDE-CHOICE(log-points-system-lines): a reward counts only as a system line - "] : You have received N [Weapon Set ]Passive Skill Point(s)." right
    // after the line's bracket - so a chat line quoting it ("] #Someone: You have received ...") is not counted | IMPLIES: a reward GGG words
    // differently in 1.0 is not counted until this pattern is changed.
    static readonly Regex Reward = new(@"\] : You have received (?<n>\d+) (?<ws>Weapon Set )?Passive Skill Points?\.?\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly byte[] LevelBytes = Encoding.ASCII.GetBytes(" is now level ");
    static readonly byte[] RewardBytes = Encoding.ASCII.GetBytes("You have received ");
    const int Piece = 1 << 20;

    static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);

    /// <summary>The whole count, read from the log's end backwards. Throws IOException / UnauthorizedAccessException as File does.</summary>
    public static GameLogPoints Scan(string path, CancellationToken cancel = default)
    {
        using var stream = Open(path);
        var end = LastLineEnd(stream, stream.Length);
        string? name = null, cls = null;
        int? level = null;
        int passive = 0, weapon = 0, passiveLines = 0, weaponLines = 0;
        int pendingP = 0, pendingW = 0, pendingPL = 0, pendingWL = 0;
        var stop = false;
        long read = 0;

        // One line, newest first: a reward waits for the level-up line above it; that line says whose it is.
        void Line(ReadOnlySpan<byte> bytes)
        {
            if (bytes.IndexOf(RewardBytes) >= 0)
            {
                var m = Reward.Match(Encoding.UTF8.GetString(bytes));
                if (!m.Success || !int.TryParse(m.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return;
                if (m.Groups["ws"].Success) { pendingW += n; pendingWL++; } else { pendingP += n; pendingPL++; }
                return;
            }
            if (bytes.IndexOf(LevelBytes) < 0) return;
            var l = LevelUp.Match(Encoding.UTF8.GetString(bytes).TrimEnd('\r'));
            if (!l.Success || !int.TryParse(l.Groups["lvl"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var lvl)) return;
            var who = l.Groups["name"].Value;
            if (name is null) { name = who; cls = l.Groups["cls"].Value.Trim(); level = lvl; }
            if (who == name)
            {
                passive += pendingP; weapon += pendingW; passiveLines += pendingPL; weaponLines += pendingWL;
                // CLAUDE-CHOICE(log-points-stop-at-level-2): the character's "is now level 2" line is its start - nothing before it is read | IMPLIES:
                // a character deleted and made again with the same name counts from the newest one's start only.
                if (lvl <= 2) stop = true;
            }
            pendingP = pendingW = pendingPL = pendingWL = 0;
        }

        var carry = Array.Empty<byte>();
        var buffer = new byte[Piece];
        var pos = end;
        while (pos > 0 && !stop)
        {
            cancel.ThrowIfCancellationRequested();
            var size = (int)Math.Min(Piece, pos);
            pos -= size;
            stream.Position = pos;
            stream.ReadExactly(buffer, 0, size);
            read += size;
            // This piece and the start of the line it ends in (carried from the piece after it).
            var data = carry.Length == 0 ? buffer.AsSpan(0, size) : Join(buffer.AsSpan(0, size), carry).AsSpan();
            var first = data.IndexOf((byte)'\n');
            var lastEnd = data.Length;
            for (var i = data.Length - 1; i >= 0 && !stop; i--)
            {
                if (data[i] != (byte)'\n') continue;
                if (i + 1 < lastEnd) Line(data[(i + 1)..lastEnd]);
                lastEnd = i;
                if (i == first) break;
            }
            if (stop) break;
            // What is before the piece's first newline is the end of a line that starts in the piece before (or the file's first line).
            carry = (first < 0 ? data : data[..first]).ToArray();
            if (pos == 0 && carry.Length > 0) Line(carry);
        }
        return new GameLogPoints
        {
            PassivePoints = passive, WeaponSetPoints = weapon, PassiveLines = passiveLines, WeaponSetLines = weaponLines,
            CharacterClass = cls, Level = level, Character = name, ReadTo = end, BytesRead = read,
        };
    }

    static byte[] Join(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var all = new byte[a.Length + b.Length];
        a.CopyTo(all);
        b.CopyTo(all.AsSpan(a.Length));
        return all;
    }

    /// <summary>The position just after the last newline at or before `length` (a line still being written is left for the next read).</summary>
    static long LastLineEnd(FileStream stream, long length)
    {
        var buffer = new byte[64 * 1024];
        var pos = length;
        while (pos > 0)
        {
            var size = (int)Math.Min(buffer.Length, pos);
            stream.Position = pos - size;
            stream.ReadExactly(buffer, 0, size);
            var i = buffer.AsSpan(0, size).LastIndexOf((byte)'\n');
            if (i >= 0) return pos - size + i + 1;
            pos -= size;
        }
        return 0;
    }

    /// <summary>
    /// `before` brought up to date with what the game added since: only the new whole lines are read. A new log (smaller than what was read) or a
    /// level-up line of another character (a character switch) reads the whole count again (<see cref="Scan"/>).
    /// </summary>
    public static GameLogPoints Update(string path, GameLogPoints before, CancellationToken cancel = default)
    {
        long length;
        using (var probe = Open(path)) length = probe.Length;
        if (length < before.ReadTo || !before.Known) return Scan(path, cancel);
        if (length == before.ReadTo) return before with { BytesRead = 0 };
        using var stream = Open(path);
        var end = LastLineEnd(stream, length);
        if (end <= before.ReadTo) return before with { BytesRead = 0 };
        stream.Position = before.ReadTo;
        var bytes = new byte[end - before.ReadTo];
        stream.ReadExactly(bytes);
        var now = before with { BytesRead = bytes.Length, ReadTo = end };
        foreach (var raw in Encoding.UTF8.GetString(bytes).Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line.Contains("You have received ", StringComparison.Ordinal) && Reward.Match(line) is { Success: true } r
                && int.TryParse(r.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            {
                now = r.Groups["ws"].Success
                    ? now with { WeaponSetPoints = now.WeaponSetPoints + n, WeaponSetLines = now.WeaponSetLines + 1 }
                    : now with { PassivePoints = now.PassivePoints + n, PassiveLines = now.PassiveLines + 1 };
            }
            else if (line.Contains(" is now level ", StringComparison.Ordinal) && LevelUp.Match(line) is { Success: true } l
                     && int.TryParse(l.Groups["lvl"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var lvl))
            {
                if (l.Groups["name"].Value != before.Character) return Scan(path, cancel);
                now = now with { Level = lvl, CharacterClass = l.Groups["cls"].Value.Trim() };
            }
        }
        return now;
    }
}
