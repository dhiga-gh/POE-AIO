using System.Globalization;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.Campaign;

/// <summary>What one log line changed.</summary>
[Flags]
public enum GameLogChange
{
    None = 0,
    /// <summary>A "Generating level N area" line: a new area (its name comes on a later line).</summary>
    AreaEntered = 1,
    /// <summary>A "[SCENE] Set Source [NAME]" line gave the current area its display name.</summary>
    AreaNamed = 2,
    /// <summary>A ": NAME (CLASS) is now level N" line changed the character, class or level.</summary>
    LevelChanged = 4,
}

/// <summary>
/// Reads the game's log (Client.txt) one line at a time into a <see cref="CampaignState"/>. Only the message part of a line is matched (the prefix
/// before it - date, time, ticks, an id, "[DEBUG Client 36300]" - varies). No file access: <see cref="GameLog"/> feeds it while tailing, the command
/// line's campaign-log feeds it a whole file. Not thread-safe; one owner feeds it.
/// </summary>
public sealed class GameLogParser
{
    // Real PoE2 lines (12-06 brief):
    //   2025/01/01 12:00:00 123456789 abcdef [DEBUG Client 36300] Generating level 1 area "G1_1" with seed 1608264788
    //   2025/01/01 12:00:01 123456790 abcdef [INFO Client 36300] [SCENE] Set Source [The Riverbank]
    //   2025/01/01 12:05:00 123456999 abcdef [INFO Client 36300] : sudo_zap (Sorceress) is now level 12
    static readonly Regex Generating = new(@"Generating level (?<lvl>\d+) area ""(?<code>[^""]+)"" with seed (?<seed>\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex Scene = new(@"\[SCENE\] Set Source \[(?<name>.*)\]\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    // CLAUDE-CHOICE(level-line-match): the level-up message must follow " : " (or start the line) and the name has no spaces, colons or brackets |
    // IMPLIES: a chat line ("#Bob: ... is now level 90") does not match, as chat puts its channel mark and the speaker's name before the colon.
    static readonly Regex LevelUp = new(@"(?:^|\s): (?<name>[^\s():]+) \((?<cls>[^()]+)\) is now level (?<lvl>\d+)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex Stamp = new(@"^(?<t>\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2})", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public CampaignState State { get; private set; } = CampaignState.Empty;

    /// <summary>Reads one line (without its line break) and says what it changed; lines that are none of the three change nothing.</summary>
    public GameLogChange Feed(string line)
    {
        if (string.IsNullOrEmpty(line)) return GameLogChange.None;

        if (line.Contains("Generating level ", StringComparison.Ordinal) && Generating.Match(line) is { Success: true } g)
        {
            if (!int.TryParse(g.Groups["lvl"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var lvl)
                || !long.TryParse(g.Groups["seed"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seed))
                return GameLogChange.None;
            // A new area: its name is cleared until its own Set Source line, so the last area's name is never shown for it.
            State = State with { AreaCode = g.Groups["code"].Value, AreaLevel = lvl, Seed = seed, AreaAt = TimeOf(line), AreaName = null, AreaNameAt = null };
            return GameLogChange.AreaEntered;
        }

        if (line.Contains("[SCENE] Set Source [", StringComparison.Ordinal) && Scene.Match(line) is { Success: true } s)
        {
            var name = s.Groups["name"].Value.Trim();
            // CLAUDE-CHOICE(scene-unknown-ignored): "(unknown)" is ignored as "(null)" is - his log (12-06 18:26:19-20) writes "[SCENE] Set Source
            // [(null)]" then "[SCENE] Set Source [(unknown)]" with no Generating line on going back to the login / character select screen (and once at
            // the game's start) | IMPLIES: the panel keeps the last zone there instead of a zone called "(unknown)"; a real zone is never named so.
            if (name.Length == 0 || name is "(null)" or "(unknown)") return GameLogChange.None;
            // CLAUDE-CHOICE(scene-names-once): a Set Source names the area only while it has no name yet (after its Generating line); later scene lines
            // in the same area change nothing. Found 12-07 (the fresh check of round 14's campaign fix, F1, VERIFIED in his game's log): opening the
            // world map in Clearfell Encampment wrote "Set Source [Clearfell Encampment]", "[Act 1]", "[(null)]", "[Clearfell Encampment]" with no
            // Generating line, so the panel would have shown a zone called "Act 1" | IMPLIES: a map or waypoint screen never shows as a zone; a repeated
            // scene line raises no second event; a Set Source before any Generating line still names the (unknown) area once.
            if (State.AreaName is not null) return GameLogChange.None;
            State = State with { AreaName = name, AreaNameAt = TimeOf(line) };
            return GameLogChange.AreaNamed;
        }

        if (line.Contains(" is now level ", StringComparison.Ordinal) && LevelUp.Match(line) is { Success: true } l)
        {
            if (!int.TryParse(l.Groups["lvl"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var level)) return GameLogChange.None;
            var name = l.Groups["name"].Value;
            var cls = l.Groups["cls"].Value.Trim();
            // CLAUDE-CHOICE(level-latest-wins): the latest level-up line wins, whichever character it names | IMPLIES: if the game logs a party member's
            // level-up too (not known), the state shows that character until the next line of his own; switching characters shows the old one's level
            // until the new one levels (the log has no line naming the character played on entering an area).
            var changed = name != State.CharacterName || cls != State.CharacterClass || level != State.Level;
            State = State with { CharacterName = name, CharacterClass = cls, Level = level, LevelAt = TimeOf(line) };
            return changed ? GameLogChange.LevelChanged : GameLogChange.None;
        }

        return GameLogChange.None;
    }

    /// <summary>
    /// The line's own time, read as local time.
    /// CLAUDE-CHOICE(log-line-time): the time written at the start of the line ("2025/01/01 12:00:00", the PC's local time), else the time the line was
    /// read | IMPLIES: the state's times are when the game wrote the lines (right after a recovery from the end, too), not when the reader saw them.
    /// </summary>
    static DateTime TimeOf(string line) =>
        Stamp.Match(line) is { Success: true } m
        && DateTime.TryParseExact(m.Groups["t"].Value, "yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var t)
            ? t
            : DateTime.Now;
}
