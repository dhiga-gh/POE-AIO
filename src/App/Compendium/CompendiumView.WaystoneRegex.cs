using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The Waystone regex builder on the Regex sub-tab (Dillon 12-18 15:21 UTC): "I want the regex to show or like have a waystone builder. So like we have an
/// internal regex here where I can like build a regex for like a search bar, and you just set like how much item rarity, how much efficiency, all of these, or
/// effectiveness, or whatever it's called. Like you set all of those, and then it just gives you a regex you can copy and paste. Like I want magic rarity, all
/// of that." The regex itself is WaystoneRegex's (Core); this is its panel on the pane's right, where the editor opens - one of the two at a time.
/// CLAUDE-CHOICE(waystone-regex-panel): a "Waystone regex" button left of "+ New regex" opens it; the regex is made again at every key and click; Copy copies
/// it as a card's click does; Save as a card opens the editor filled (a title from what is set, the regex, a note) for his Save | IMPLIES: nothing is saved
/// until he presses the editor's Save; what he typed in the builder stays while the app runs and is gone after a restart.
/// CLAUDE-CHOICE(waystone-regex-rarity-one): the Waystone's rarity is one pick of Any, Normal, Magic and Rare, as the other switches of the app | IMPLIES:
/// "magic or rare" is two regexes.
/// </summary>
public partial class CompendiumView
{
    void WaystoneRegexOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_regexEditorOpen) CloseRegexEditor();
        OpenPane(WaystoneRegexPanel);
        ShowWaystoneRegex();
        Theme.Motion.Switched(WaystoneRegexPanel, "compendium waystone regex", "open");
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => WsItemRarity.Focus());
    }

    // T166: the builder fades out and is collapsed (ClosePane, compendium-pane-close-fade); its group forgets "open", so it slides in each time it opens.
    void WaystoneRegexClose_Click(object sender, RoutedEventArgs e) => ClosePane(WaystoneRegexPanel, "compendium waystone regex");

    void WaystoneRegexBox_Changed(object sender, TextChangedEventArgs e) => ShowWaystoneRegex();

    void WaystoneRegexPick_Checked(object sender, RoutedEventArgs e) => ShowWaystoneRegex();

    /// <summary>Only digits are typed into the number boxes.</summary>
    void WaystoneRegexDigits_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);

    void WaystoneRegexClear_Click(object sender, RoutedEventArgs e)
    {
        foreach (var box in WaystoneBoxes()) box.Text = "";
        WsRarityAny.IsChecked = true;
        WsCorruptEither.IsChecked = true;
        ShowWaystoneRegex();
    }

    TextBox[] WaystoneBoxes() => [WsItemRarity, WsMonsterRarity, WsEffectiveness, WsPackSize, WsDropChance, WsTierFrom, WsTierTo];

    /// <summary>A box's number: its digits (a pasted "40%" is 40); null when it has none or is 0.</summary>
    static int? Number(TextBox box)
    {
        var digits = new string(box.Text.Where(char.IsAsciiDigit).ToArray());
        return digits.Length > 0 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    }

    WaystoneRegexWants WaystoneWants() => new()
    {
        ItemRarity = Number(WsItemRarity),
        MonsterRarity = Number(WsMonsterRarity),
        Effectiveness = Number(WsEffectiveness),
        PackSize = Number(WsPackSize),
        DropChance = Number(WsDropChance),
        TierFrom = Number(WsTierFrom),
        TierTo = Number(WsTierTo),
        Normal = WsRarityNormal.IsChecked == true,
        Magic = WsRarityMagic.IsChecked == true,
        Rare = WsRarityRare.IsChecked == true,
        Corrupted = WsCorruptYes.IsChecked == true ? true : WsCorruptNo.IsChecked == true ? false : null,
    };

    /// <summary>The regex made again from what is set, its length under it (red past the game's 250).</summary>
    void ShowWaystoneRegex()
    {
        // The switches' first Checked comes while the window's parts are still being made.
        if (WaystoneRegexText is null || WaystoneRegexLength is null || WsCorruptNo is null || WsDropChance is null || WsTierTo is null) return;
        var regex = WaystoneRegex.Of(WaystoneWants());
        WaystoneRegexText.Text = regex;
        var n = regex.Length;
        var tooLong = n > WaystoneRegex.GameLimit;
        WaystoneRegexLength.Text = n == 0 ? "Nothing set yet: every Waystone is kept."
            : $"{(n == 1 ? "1 character" : n.ToString("N0", CultureInfo.InvariantCulture) + " characters")} of the {WaystoneRegex.GameLimit} the game's search box takes"
              + (tooLong ? " - too long: the game cuts it off." : "");
        WaystoneRegexLength.Foreground = (Brush)FindResource(tooLong ? "VerdictWorse" : "OnSurfaceMuted");
        WaystoneRegexCopyButton.IsEnabled = WaystoneRegexSaveButton.IsEnabled = n > 0;
        WaystoneRegexNotice.Text = "";
    }

    void WaystoneRegexCopy_Click(object sender, RoutedEventArgs e)
    {
        var w = WaystoneWants();
        CopyRegexText(WaystoneRegex.Title(w), WaystoneRegex.Of(w));
    }

    void WaystoneRegexSave_Click(object sender, RoutedEventArgs e)
    {
        var w = WaystoneWants();
        var regex = WaystoneRegex.Of(w);
        if (regex.Length == 0) return;
        OpenRegexEditor(null);
        RegexTitleBox.Text = WaystoneRegex.Title(w);
        RegexTextBox.Text = regex;
        RegexNotesBox.Text = "Made with the Waystone regex builder.";
    }

    /// <summary>POE2PT_WAYSTONE_REGEX, Claude's check runs only (ApplyCheckRequest): the builder opened with "ir=40;mr=30;ef=20;ps=5;dc=50;tier=15-16;
    /// rarity=magic;corrupted=no", for a picture of it.</summary>
    void OpenWaystoneRegexForCheck(string wants)
    {
        WaystoneRegexOpen_Click(this, new RoutedEventArgs());
        foreach (var part in wants.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (key, value) = part.IndexOf('=') is > 0 and var at ? (part[..at].Trim().ToLowerInvariant(), part[(at + 1)..].Trim()) : (part.ToLowerInvariant(), "");
            switch (key)
            {
                case "ir": WsItemRarity.Text = value; break;
                case "mr": WsMonsterRarity.Text = value; break;
                case "ef": WsEffectiveness.Text = value; break;
                case "ps": WsPackSize.Text = value; break;
                case "dc": WsDropChance.Text = value; break;
                case "tier":
                    var ends = value.Split('-');
                    WsTierFrom.Text = ends[0];
                    WsTierTo.Text = ends.Length > 1 ? ends[1] : ends[0];
                    break;
                case "rarity":
                    (value.ToLowerInvariant() switch { "normal" => WsRarityNormal, "magic" => WsRarityMagic, "rare" => WsRarityRare, _ => WsRarityAny }).IsChecked = true;
                    break;
                case "corrupted":
                    (value.ToLowerInvariant() switch { "yes" => WsCorruptYes, "no" => WsCorruptNo, _ => WsCorruptEither }).IsChecked = true;
                    break;
            }
        }
        Log.Info($"Compendium check: the Waystone regex builder opened with {wants}: {WaystoneRegexText.Text} ({WaystoneRegexText.Text.Length} characters)");
    }
}
