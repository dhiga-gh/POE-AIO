using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PoE2PriceTool.App.Campaign;

namespace PoE2PriceTool.App.Compendium;

/// <summary>One of a zone's guide pictures in the middle column: its chip ("Layout 1 of 2"), the picture once fetched, or why it is not there.</summary>
public sealed class ZonePicture : INotifyPropertyChanged
{
    ImageSource? _image;
    string _status = "loading the guide's picture ...";
    public string Caption { get; init; } = "";
    public string Url { get; init; } = "";
    public ImageSource? Image { get => _image; set { _image = value; Changed(nameof(Image)); } }
    public string Status { get => _status; set { _status = value; Changed(nameof(Status)); } }
    void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// The Campaign sub-tab (design 14b): the acts and their zones with their monster level (areas.json, the game's WorldAreas), the picked zone's layout
/// pictures from the campaign guide stacked in the middle, and the guide's notes on the right. The guide comes through <see cref="CompendiumGuide"/>
/// (the hook campaign mode shares); its pictures through <see cref="GuidePictures"/>, in memory only.
/// </summary>
public partial class CompendiumView
{
    ActEntry? _act;
    ZoneRow? _zone;
    bool _guideAsked;
    bool _readingHooked;
    string _guideState = "";

    void FillCampaign()
    {
        ActPills.ItemsSource = _index!.Acts;
        if (_index.Acts.Count > 0) PickAct(_index.Acts[0]);
    }

    void Act_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ActEntry act } && act != _act) PickAct(act);
    }

    void PickAct(ActEntry act)
    {
        foreach (var a in _index!.Acts) a.IsPicked = a == act;
        _act = act;
        ApplyZoneFilter();
    }

    /// <summary>
    /// CLAUDE-CHOICE(compendium-zone-search): with words in the search, the zones of every act that match are listed (the act pill stays as picked); with
    /// none, the picked act's zones | IMPLIES: typing a zone's name finds it without knowing its act.
    /// </summary>
    void ApplyZoneFilter()
    {
        if (_index is null || _act is null) return;
        var words = SearchWords(Campaign);
        var zones = words.Length == 0 ? _act.Zones : _index.Acts.SelectMany(a => a.Zones).Where(z => CompendiumIndex.Matches(z.Search, words)).ToList();
        ZoneList.ItemsSource = zones;
        Theme.Motion.RiseNew(ZoneList, "compendium ZoneList", z => z); // T166: compendium-lists-rise (CompendiumView.Uniques.cs); a zone is its row
        ZoneList.SelectedItem = _zone is not null && zones.Contains(_zone) ? _zone : zones.FirstOrDefault();
        ShowZone();
    }

    void ZoneList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowZone();

    /// <summary>The Campaign sub-tab was shown: the guide is asked for once (never in a check run - TestMode reaches no site).</summary>
    void CampaignOpened()
    {
        if (!_readingHooked)
        {
            // The guide's reading (the load at start's, campaign mode's, a later one of the missing acts) says where it is in the tab's state line.
            _readingHooked = true;
            CampaignMode.GuideReadingChanged += OnGuideReading;
        }
        if (_guideAsked || CompendiumGuide.Current is { Acts.Count: > 0 }) return;
        if (TestMode)
        {
            _guideState = "the guide is not read in check runs";
            ShowZone();
            return;
        }
        _guideAsked = true;
        _ = ReadGuideAsync();
    }

    async Task ReadGuideAsync()
    {
        _guideState = CampaignMode.GuideReading ?? "Reading the guide's four act pages ...";
        ShowZone();
        try
        {
            var guide = await CompendiumGuide.GetAsync();
            _guideState = CampaignMode.GuideReading ?? StateOf(guide);
            if (guide.Acts.Count == 0) _guideAsked = false; // the next open tries again
        }
        catch (Exception ex)
        {
            Log.Error("Compendium", "the campaign guide was not read", ex);
            _guideState = "the guide was not read: " + ex.Message;
            _guideAsked = false;
        }
        ShowZone();
    }

    /// <summary>Campaign mode handed over its guide (or the Compendium's own read finished): the zone is shown again with its pictures and notes.</summary>
    void OnGuideReady(Guide guide)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => OnGuideReady(guide)); return; }
        if (guide.Acts.Count > 0) _guideState = CampaignMode.GuideReading ?? StateOf(guide);
        if (_index is not null) ShowZone();
    }

    /// <summary>The guide's reading moved on (CampaignMode.GuideReading): its words are the tab's state line while it runs, then what it read.</summary>
    void OnGuideReading()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => OnGuideReading()); return; }
        if (CampaignMode.GuideReading is { } now) _guideState = now;
        else if (CompendiumGuide.Current is { } read) _guideState = StateOf(read);
        if (_index is null) return;
        // A zone whose pictures are shown keeps them (ShowZone would fetch them again at every step of a reading): only the state line changes.
        if (_zone is not null && CompendiumGuide.Current is { } guide && guide.Acts.Any(a => a.Act == _zone.Area.Act)) GuideState.Text = _guideState;
        else ShowZone();
    }

    /// <summary>The tab's state line for a guide that has been read: empty with every act, else what was read and why the rest was not - and, while a
    /// later reading of the missing acts waits for its minute, that it comes.</summary>
    static string StateOf(Guide guide)
    {
        if (guide.Failures.Count == 0) return "";
        var why = string.Join("; ", guide.Failures.OrderBy(f => f.Key).Select(f => $"act {f.Key}: {f.Value}"));
        var later = CampaignMode.MissingReadWaiting ? " - read again in a minute" : "";
        return guide.Acts.Count == 0 ? $"the guide was not read: {why}{later}" : $"acts {string.Join(", ", guide.Acts.Select(a => a.Act))} read; {why}{later}";
    }

    void ShowZone()
    {
        _zone = ZoneList.SelectedItem as ZoneRow;
        GuideState.Text = _guideState;
        if (_zone is null)
        {
            ZoneTitle.Text = ZoneSub.Text = ZonePictureCount.Text = "";
            ZonePictures.ItemsSource = null;
            ZoneNotes.ItemsSource = null;
            NoPictures.Visibility = Visibility.Collapsed;
            NotesEmpty.Visibility = Visibility.Collapsed;
            return;
        }
        var area = _zone.Area;
        var actTitle = _index!.Acts.FirstOrDefault(a => a.Number == area.Act)?.Title ?? $"Act {area.Act}";
        ZoneTitle.Text = area.Name.ToUpperInvariant();
        ZoneSub.Text = $"{actTitle} · monster level {area.Level}" + (area.Waypoint ? " · waypoint" : "");

        var guide = CompendiumGuide.Current;
        if (guide is not { Acts.Count: > 0 })
        {
            // THE CAMPAIGN HOOK's waiting state: the zones are the game's; the pictures and notes come when the guide is there.
            ZonePictures.ItemsSource = null;
            ZoneNotes.ItemsSource = null;
            ZonePictureCount.Text = "";
            NoPictures.Visibility = Visibility.Visible;
            NoPicturesText.Text = "The guide's pictures load when the guide has been read" + (_guideState.Length > 0 ? $"\n({_guideState})" : ".");
            NotesEmpty.Visibility = Visibility.Visible;
            NotesEmpty.Text = "The guide's notes load with its pictures.";
            return;
        }
        var all = guide.Matches(area.Name);
        // A name the guide holds in several acts (a revisited zone) takes this act's; else every match.
        var zones = all.Where(z => z.Act == area.Act).ToList() is { Count: > 0 } same ? same : all.ToList();
        var pictures = new List<ZonePicture>();
        foreach (var group in zones.SelectMany(z => z.Pictures).GroupBy(p => p.Kind))
        {
            var list = group.ToList();
            for (var i = 0; i < list.Count; i++)
                pictures.Add(new ZonePicture { Caption = $"{group.Key} {i + 1} of {list.Count}", Url = list[i].Url });
        }
        ZonePictures.ItemsSource = pictures;
        // T166: compendium-lists-rise (CompendiumView.Uniques.cs) - a picture is known by its address (its row is made again at every draw), a note by its
        // title and lines, so the guide's reading drawing the same zone again moves nothing
        Theme.Motion.RiseNew(ZonePictures, "compendium ZonePictures", p => p is ZonePicture x ? x.Url : p);
        var layouts = pictures.Count(p => p.Caption.StartsWith(GuidePicture.Layout, StringComparison.Ordinal));
        ZonePictureCount.Text = pictures.Count == 0 ? "" : $"{layouts} {(layouts == 1 ? "layout" : "layouts")}" + (pictures.Count > layouts ? $" · {pictures.Count - layouts} clues" : "");
        NoPictures.Visibility = pictures.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // A zone of an act whose page was not read says so (12-07: "The guide has no page for this zone." stood for Act 1's zones while act 1 had only
        // failed to load - "right now it just kind of looks like it's broken").
        var actMissing = zones.Count == 0 && guide.Failures.TryGetValue(area.Act, out var why) ? why : null;
        NoPicturesText.Text = zones.Count > 0 ? "The guide has no picture of this zone."
            : actMissing is not null
                ? $"The guide's act {area.Act} page could not be read ({actMissing})" +
                  (CampaignMode.GuideReading is { } reading ? $" - {reading}" : CampaignMode.MissingReadWaiting ? " - it is read again in a minute." : ".")
                : "The guide has no page for this zone.";
        var sections = zones.SelectMany(z => z.Sections).Where(s => s.Lines.Count > 0).ToList();
        ZoneNotes.ItemsSource = sections.Select(s => new { Title = s.Title.ToUpperInvariant(), s.Lines }).ToList();
        Theme.Motion.RiseNew(ZoneNotes, "compendium ZoneNotes", n => n);
        NotesEmpty.Visibility = sections.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NotesEmpty.Text = actMissing is not null ? "The guide's notes come with its act's page." : "The guide has no notes for this zone.";
        foreach (var p in pictures) _ = FetchPictureAsync(p);
    }

    static async Task FetchPictureAsync(ZonePicture picture)
    {
        try
        {
            picture.Image = await GuidePictures.GetAsync(picture.Url);
            picture.Status = "";
        }
        catch (Exception ex)
        {
            picture.Status = "The picture was not loaded: " + ex.Message;
        }
    }
}
