using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows.Controls;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The agent's open_compendium (MainWindow.AgentScreens.cs): a sub-tab, a group in its first menu, the search box's words and a card or a zone picked,
/// done through the same controls a click uses (the sub-tab's pill, the list's selection, the search box, the card's pick), so the page looks as if he
/// had clicked it. Dillon 12-06 17:50: "So if I'm like go to campaign act 3, the Grellwood sort of thing. Pull up modifiers, find me this thing ...
/// Find me this skill gem as well, search in the compendium."
/// </summary>
public partial class CompendiumView
{
    /// <summary>
    /// Shows what the agent asked for and says what is on screen. `section`: campaign, modifiers, uniques or skills; `group`: an item class
    /// (modifiers), a unique group (uniques), a gem kind or a group of the Skills sub-tab's second menu (skills); `search`: the search box's words;
    /// `pick`: a card's name (a modifier, a unique, a gem) or a zone's (campaign); `act`: the campaign's act.
    /// The data loads the first time the page is shown (OnVisibleChanged): this waits for it, up to 40 s (the relay gives a tool 60 s).
    /// CLAUDE-CHOICE(compendium-agent-search-cleared): a search not given empties the sub-tab's search box | IMPLIES: a group or a pick the agent asks
    /// for is never hidden by words an earlier ask (or he) typed; his own search on that sub-tab is cleared by an agent ask that gives none.
    /// CLAUDE-CHOICE(compendium-agent-loose-names): a name is matched leniently - exactly first, then a name that holds the words, then the same letters
    /// with doubled letters counted once ("Grellwood" finds "The Grelwood") | IMPLIES: a misheard spelling still finds its card or zone; the first
    /// match in the list's order wins when several hold the words.
    /// CLAUDE-CHOICE(compendium-agent-zone-any-act): a zone that is not in the act asked for is looked for in every act, and its own act is picked |
    /// IMPLIES: "act 3, the Grelwood" shows the Grelwood under act 1 (where the game has it) and the answer says so.
    /// </summary>
    internal async Task<string> ShowForAgentAsync(string section, string? group, string? search, string? pick, int? act)
    {
        // Dillon 12-11 (his message after the regex tab): "how hard is it to add to the mcp tab changing suppport for the tabs keywords, regex, skill
        // tree, filterblade if nominal can we also do this". The agent's names for them: keywords, regex, skill_tree, filterblade.
        section = section switch { "skill_tree" or "skilltree" or "skill tree" => Tree, "regexes" => Regexes, "filter_blade" => FilterBlade, _ => section };
        // CLAUDE-CHOICE(compendium-agent-web-tabs): skill_tree and filterblade only switch to their tab (they are web pages: no search box, no cards
        // for a pick), and say so when a group, search or pick came with them | IMPLIES: the agent can show them; what is on the page is his to use.
        if (section is Tree or FilterBlade)
        {
            (section == Tree ? TabTree : TabFilterBlade).IsChecked = true;
            var ignored = new[] { ("group", group), ("search", search), ("pick", pick) }.Where(x => x.Item2 is { Length: > 0 }).Select(x => x.Item1).ToList();
            return $"Compendium, {(section == Tree ? "skill tree" : "FilterBlade")}: shown" +
                   (ignored.Count > 0 ? $". Note: {string.Join(", ", ignored)} not used - it is a web page with no search box or cards here" : "") + ".";
        }
        // T85: the page's first open not shown yet - the sub-tab asked for is picked now, so the first fill starts with it (compendium-fill-shown-first).
        if (_index is null)
            switch (section)
            {
                case Campaign: TabCampaign.IsChecked = true; break;
                case Modifiers: TabModifiers.IsChecked = true; break;
                case Uniques: TabUniques.IsChecked = true; break;
                case Skills: TabSkills.IsChecked = true; break;
                case Keywords: TabKeywords.IsChecked = true; break;
                case Regexes: TabRegex.IsChecked = true; break;
            }
        var wait = Stopwatch.StartNew();
        while (_index is null && wait.Elapsed < TimeSpan.FromSeconds(40))
        {
            if (LoadingBar.Visibility != System.Windows.Visibility.Visible && _started && wait.Elapsed > TimeSpan.FromSeconds(2)) break; // the load gave up
            await Task.Delay(200);
        }
        if (_index is null) return "The Compendium's data is not loaded: " + LoadingText.Text;
        var said = new List<string>();

        switch (section)
        {
            case Campaign:
                TabCampaign.IsChecked = true;
                if (act is { } n)
                {
                    if (_index.Acts.FirstOrDefault(a => a.Number == n) is { } entry) PickAct(entry);
                    else said.Add($"there is no act {n} (acts: {string.Join(", ", _index.Acts.Select(a => a.Number))})");
                }
                break;
            case Modifiers:
                TabModifiers.IsChecked = true;
                await ModifiersFilledAsync(); // compendium-families-ahead: its first class built off the window's thread
                if (group is not null)
                {
                    var classes = _index.ModClasses;
                    if (FindLoose(classes, group, c => c.Name, c => c.Id) is { } cls)
                    {
                        ClassList.SelectedItem = cls;
                        ClassList.ScrollIntoView(cls);
                    }
                    else said.Add($"no item class \"{group}\" (some: {string.Join(", ", classes.Take(12).Select(c => c.Name))} ...)");
                }
                break;
            case Uniques:
                TabUniques.IsChecked = true;
                if (group is not null)
                {
                    if (FindLoose(_index.UniqueGroups, group, g => g.Name) is { } g) UniqueGroupList.SelectedItem = g;
                    else said.Add($"no unique group \"{group}\" (groups: {string.Join(", ", _index.UniqueGroups.Select(x => x.Name))})");
                }
                break;
            case Skills:
                TabSkills.IsChecked = true;
                if (group is not null)
                {
                    if (FindLoose(_index.GemKinds, group, k => k.Name, k => k.Kind) is { } kind) GemKindList.SelectedItem = kind;
                    else
                    {
                        // A group of the second menu ("Bows", "Uncut Support Gem (Level 3)"): under the kind that has it.
                        GemGroup? found = null;
                        foreach (var k in _index.GemKinds.Where(k => k.Kind.Length > 0))
                        {
                            GemKindList.SelectedItem = k;
                            if (FindLoose(GemGroupList.Items.OfType<GemGroup>().ToList(), group, x => x.Name) is { } gg)
                            {
                                found = gg;
                                break;
                            }
                        }
                        if (found is not null) GemGroupList.SelectedItem = found;
                        else
                        {
                            GemKindList.SelectedItem = _index.EveryGem;
                            said.Add($"no gem kind or group \"{group}\"");
                        }
                    }
                }
                break;
            case Keywords:
                TabKeywords.IsChecked = true;
                break;
            case Regexes:
                TabRegex.IsChecked = true;
                EnsureRegexes();
                break;
            default:
                return $"There is no Compendium section \"{section}\": campaign, modifiers, uniques, skills, keywords, regex, skill_tree or filterblade.";
        }

        // The search box, as typing in it does (each sub-tab keeps its own words), applied at once rather than after the box's short pause.
        SearchBox.Text = search ?? "";
        _searches[_sub] = SearchBox.Text;
        _searchTimer.Stop();
        ApplySearch();

        string? picked = null;
        if (pick is { Length: > 0 })
        {
            // T87 / the fresh check's S1: a name is looked for as said (exactly, holding the words, the same letters) on the shown list and then on the
            // widest list - every act's zones, every unique, every gem - and only when none holds it, by closeness (NameMatch, agent-names-closest) on
            // that widest list; a name taken by closeness is said ("taken as"). Before this, the closeness pass ran on the shown act first, so "The
            // Galai Gates" asked with act 2 shown opened The Halani Gates.
            string? takenAs = null;
            var wanted = pick;
            T? Find<T>(IReadOnlyList<T> shown, IReadOnlyList<T> widest, Func<T, string> name) where T : class
            {
                if ((FindLoose(shown, wanted, name) ?? FindLoose(widest, wanted, name)) is { } named) return named;
                var near = PoE2PriceTool.App.Agent.NameMatch.Best(widest, wanted, name);
                if (near is not null) takenAs = name(near);
                return near;
            }
            switch (section)
            {
                case Modifiers when Find(PickableFamilies(), PickableFamilies(), f => f.Text) is { } family: // a folded section's cards too (compendium-sections-start-folded)
                    PickFamily(family);
                    picked = family.Text;
                    break;
                case Uniques:
                {
                    var shownUniques = (UniqueGroupList.SelectedItem as UniqueGroup)?.Items.Where(u => CompendiumIndex.Matches(u.Search, SearchWords(Uniques))).ToList() ?? [];
                    var every = _index.AllUniques.ToList();
                    if (Find(shownUniques, every, u => u.Name) is not { } unique) break;
                    if (!shownUniques.Contains(unique)) ShowAllForAgent(Uniques, said); // found outside the shown group or search: every unique, no search
                    PickUnique(unique);
                    picked = unique.Name;
                    break;
                }
                case Skills:
                {
                    var shownGems = Cards(GemGrid).OfType<GemRow>().ToList();
                    if (Find(shownGems, _index.Gems, g => g.Name) is not { } gem) break;
                    if (!shownGems.Contains(gem)) ShowAllForAgent(Skills, said);
                    PickGem(gem);
                    picked = gem.Name;
                    break;
                }
                case Keywords:
                {
                    // As a keyword's link does (GoToKeyword): the keyword found is searched by its name, so it comes first; its definition is said.
                    var every = _index.Keywords.All;
                    if (Find(every, every, k => k.Term) is not { } keyword) break;
                    SearchBox.Text = keyword.Term;
                    _searches[_sub] = keyword.Term;
                    _searchTimer.Stop();
                    ApplySearch();
                    picked = $"{keyword.Term} - {keyword.DefinitionShown}";
                    break;
                }
                case Regexes:
                {
                    // CLAUDE-CHOICE(compendium-agent-regex-copy): a regex picked by its title is copied, as a click on its card copies it (the same
                    // "Copied:" notice) | IMPLIES: "copy my leveling regex" puts it on the clipboard for the game's stash search.
                    var entries = _regexes?.Entries.ToList() ?? [];
                    if (Find(entries, entries, e => e.Title) is not { } entry) break;
                    CopyRegex(new RegexRow(entry));
                    picked = $"{entry.Title} - copied to the clipboard: {entry.Regex}";
                    break;
                }
                case Campaign:
                    var zones = ZoneList.Items.OfType<ZoneRow>().ToList();
                    var zone = Find(zones, _index.Acts.SelectMany(a => a.Zones).ToList(), z => z.Name);
                    if (zone is not null && !zones.Contains(zone))
                    {
                        var owner = _index.Acts.First(a => a.Zones.Contains(zone));
                        PickAct(owner);
                        if (act is { } asked && asked != owner.Number) said.Add($"{zone.Name} is in act {owner.Number}, not act {asked}: act {owner.Number} is shown");
                    }
                    if (zone is not null)
                    {
                        ZoneList.SelectedItem = zone;
                        ZoneList.ScrollIntoView(zone);
                        picked = $"{zone.Name} ({zone.LevelText})";
                    }
                    break;
            }
            if (takenAs is not null && picked is not null)
                said.Add($"nothing is named \"{pick}\": taken as {takenAs}, the closest by spelling and sound (say it to him as {takenAs})");
            if (picked is null)
            {
                // T87: the closest names by spelling and sound on the widest list, for the model to ask him (agent-names-closest).
                var near = section switch
                {
                    Campaign => PoE2PriceTool.App.Agent.NameMatch.Closest(_index.Acts.SelectMany(a => a.Zones).ToList(), pick, z => z.Name),
                    Modifiers => PoE2PriceTool.App.Agent.NameMatch.Closest(PickableFamilies(), pick, f => f.Text),
                    Uniques => PoE2PriceTool.App.Agent.NameMatch.Closest(_index.AllUniques.ToList(), pick, u => u.Name),
                    Keywords => PoE2PriceTool.App.Agent.NameMatch.Closest(_index.Keywords.All, pick, k => k.Term),
                    Regexes => PoE2PriceTool.App.Agent.NameMatch.Closest(_regexes?.Entries.ToList() ?? [], pick, e => e.Title),
                    _ => PoE2PriceTool.App.Agent.NameMatch.Closest(_index.Gems, pick, g => g.Name),
                };
                said.Add($"nothing named \"{pick}\" is shown" + (near.Count > 0 ? $" (the closest by spelling and sound: {string.Join(", ", near)} - ask him which he meant)" : ""));
            }
        }

        var shown = section switch
        {
            Modifiers => $"{(ClassList.SelectedItem as ModClass)?.Name ?? "every modifier"}: {FamilyCount.Text}",
            Uniques => $"{(UniqueGroupList.SelectedItem as UniqueGroup)?.Name}: {UniqueCount.Text}",
            Skills => $"{GemTitle.Text.ToLowerInvariant()}: {GemCount.Text}",
            Keywords => KeywordCount.Text,
            Regexes => RegexCount.Text,
            _ => $"act {_act?.Number}: {ZoneList.Items.Count} zone{(ZoneList.Items.Count == 1 ? "" : "s")}" +
                 (ZoneList.SelectedItem is ZoneRow z ? $", {z.Name} ({z.LevelText}) shown" : ""),
        };
        return $"Compendium, {section}: {shown}" + (SearchBox.Text.Length > 0 ? $"; search \"{SearchBox.Text}\"" : "") + (picked is not null ? $"; opened {picked}" : "") +
               (said.Count > 0 ? ". Note: " + string.Join("; ", said) : "") + ".";
    }

    /// <summary>
    /// The agent's data_refresh built data/game again: a page that has been opened - its index shown, its first load failed, or still loading (waited
    /// for) - builds its index again from the new set and shows it, as its Accept does (a page not opened yet reads the new data when first shown).
    /// </summary>
    internal async Task ShowNewDataForAgentAsync(GameDataSet set)
    {
        if (!_started) return;
        var mine = ++_agentDataVersion;
        // A first load still running (OnVisibleChanged: no index yet, its bar showing) would finish after this and show the older set: this waits for it
        // to end (up to 3 minutes), so the newer set is the one shown.
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (_index is null && LoadingBar.Visibility == System.Windows.Visibility.Visible && wait.Elapsed < TimeSpan.FromMinutes(3)) await Task.Delay(200);
        var index = await Task.Run(() => CompendiumIndex.Build(set));
        if (mine != _agentDataVersion) return; // a later data_refresh's set is being shown instead
        LoadingBar.Visibility = System.Windows.Visibility.Collapsed;
        _index = index;
        ShowIndex();
        ShowShrunk(set);
        Log.Info("Compendium: shown again from the data the agent's data_refresh built.");
    }

    /// <summary>Which of the agent's data_refresh rebuilds is the latest: an older one that ends later is not shown over it.</summary>
    int _agentDataVersion;

    /// <summary>T87: a pick found outside the shown group or search - the sub-tab shows everything (its first group, the search emptied, said) so the
    /// pick is on screen.</summary>
    void ShowAllForAgent(string sub, List<string> said)
    {
        if (sub == Uniques && _index!.UniqueGroups.Count > 0) UniqueGroupList.SelectedItem = _index.UniqueGroups.FirstOrDefault(g => !g.IsNew);
        if (sub == Skills) GemKindList.SelectedItem = _index!.EveryGem;
        if (SearchBox.Text.Length == 0) return;
        said.Add($"the search \"{SearchBox.Text}\" was emptied to show it");
        SearchBox.Text = "";
        _searches[_sub] = "";
        _searchTimer.Stop();
        ApplySearch();
    }

    /// <summary>The cards a grid shows (its rows' cards, in order).</summary>
    static List<object> Cards(ItemsControl grid) =>
        grid.ItemsSource is IEnumerable<object> rows ? rows.OfType<CardRow>().SelectMany(r => r.Cards).ToList() : [];

    /// <summary>compendium-agent-loose-names: exactly, then holding the words, then the same letters with doubled letters once.</summary>
    internal static T? FindLoose<T>(IReadOnlyList<T> items, string wanted, params Func<T, string>[] names) where T : class
    {
        var w = wanted.Trim();
        return items.FirstOrDefault(i => names.Any(n => string.Equals(n(i), w, StringComparison.OrdinalIgnoreCase)))
               ?? items.FirstOrDefault(i => names.Any(n => n(i).Contains(w, StringComparison.OrdinalIgnoreCase)))
               ?? (Loose(w) is { Length: > 2 } loose ? items.FirstOrDefault(i => names.Any(n => Loose(n(i)).Contains(loose, StringComparison.Ordinal))) : null);
    }

    static string Loose(string text)
    {
        var b = new StringBuilder();
        foreach (var c in text.ToLower(CultureInfo.InvariantCulture))
            if (char.IsLetterOrDigit(c) && (b.Length == 0 || b[^1] != c)) b.Append(c);
        return b.ToString();
    }
}
