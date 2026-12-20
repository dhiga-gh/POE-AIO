namespace PoE2PriceTool.Campaign;

/// <summary>
/// What the game's log says about where the character is and what level it is: the last area entered (its code, display name, area level and seed)
/// and the last level-up line (character name, class, level), each with the time its line was written. Dillon 12-06 09:30: "a campaign mode ... a log
/// that the game can follow to see what when you enter different areas ... track what player level I am without me having to like open up a window".
/// Immutable: <see cref="GameLog.State"/> hands out a snapshot, safe to read from any thread.
/// </summary>
public sealed record CampaignState
{
    public static readonly CampaignState Empty = new();

    /// <summary>The area's code from "Generating level N area "CODE" with seed S" (e.g. G1_1, MapSunTemple); null until an area is seen.</summary>
    public string? AreaCode { get; init; }
    /// <summary>The area's display name from "[SCENE] Set Source [NAME]" after it was entered; null until that line comes ("(null)" and "(unknown)" are ignored).</summary>
    public string? AreaName { get; init; }
    public int? AreaLevel { get; init; }
    public long? Seed { get; init; }
    /// <summary>A town or hideout: the game generates those with seed 1.</summary>
    public bool IsTown => Seed == 1;
    /// <summary>When the area was entered (its Generating line's time).</summary>
    public DateTime? AreaAt { get; init; }
    /// <summary>When the area's display name was logged.</summary>
    public DateTime? AreaNameAt { get; init; }

    /// <summary>From ": NAME (CLASS) is now level N".</summary>
    public string? CharacterName { get; init; }
    public string? CharacterClass { get; init; }
    public int? Level { get; init; }
    /// <summary>When the level-up line was written.</summary>
    public DateTime? LevelAt { get; init; }

    public string AreaText => AreaCode is null
        ? "no area yet"
        : $"{AreaName ?? "(no name yet)"} [{AreaCode}] area level {AreaLevel}{(IsTown ? ", town/hideout" : "")}, seed {Seed}, entered {AreaAt:yyyy-MM-dd HH:mm:ss}";

    public string LevelText => Level is null
        ? "no level-up line yet"
        : $"{CharacterName} ({CharacterClass}) level {Level} at {LevelAt:yyyy-MM-dd HH:mm:ss}";

    public override string ToString() => $"{AreaText} | {LevelText}";
}
