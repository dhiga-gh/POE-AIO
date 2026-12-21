using System.Globalization;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PoE2PriceTool.App.Compendium;

/// <summary>A saved regex's card on the Regex sub-tab: its title, the regex, its notes, its length; picked while the editor has it open.</summary>
public sealed class RegexRow(RegexEntry entry) : Pickable
{
    public RegexEntry Entry { get; } = entry;
    public string Title => Entry.Title;
    public string Regex => Entry.Regex;
    public string Notes => Entry.Notes;
    public string LengthText => Entry.Regex.Length == 1 ? "1 character" : Entry.Regex.Length.ToString("N0", CultureInfo.InvariantCulture) + " characters";
    /// <summary>What the search box looks in: the title, the regex and the notes, lower case.</summary>
    public string Search { get; } = (entry.Title + "\n" + entry.Regex + "\n" + entry.Notes).ToLowerInvariant();
}

/// <summary>Two regex cards side by side, one row of the Regex list (as the Keywords' KeywordPair).</summary>
public sealed record RegexPair(RegexRow Left, RegexRow? Right);

/// <summary>
/// The Regex sub-tab - the owner 12-11: "can we build something for the compendium to hold regex statements then a clicking then would copy that
/// regex. it would also need notes and a title." His own regexes (config\regexes.json, <see cref="RegexLibrary"/>) as cards; a left click on a card
/// copies its regex; the pencil, or + New regex, opens the editor on the pane's right.
/// CLAUDE-CHOICE(compendium-regex-tab-place): the tab sits after Keywords, before the two web pages, two columns of cards as the Keywords tab, the editor
/// a detail panel on the right as the Skills tab's | IMPLIES: the tab needs none of the game's data - it shows before the Compendium's data has loaded
/// (and when it never loads).
/// CLAUDE-CHOICE(compendium-regex-load-on-open): regexes.json is read the first time the Compendium is shown (its pill's count from then on), and read
/// again when the tab is shown if it changed on disk | IMPLIES: an app that never opens the Compendium never reads the file; the pill has no count
/// until the Compendium is first opened.
/// </summary>
public partial class CompendiumView
{
    RegexLibrary? _regexes;
    /// <summary>The editor's entry: null with the editor open on a new one.</summary>
    RegexEntry? _regexEditing;
    bool _regexEditorOpen;
    int _regexNoticeVersion;

    /// <summary>The store read (the first time) or read again when it changed on disk; the pill's count.</summary>
    void EnsureRegexes()
    {
        if (_regexes is null)
        {
            _regexes = new RegexLibrary { SaveChanges = !TestMode };
            _regexes.Load();
        }
        else _regexes.Refresh();
        ShowRegexCount();
    }

    void ShowRegexCount() => TabRegex.Tag = (_regexes?.Entries.Count ?? 0).ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The sub-tab shown (ShowSub): the file read again if it changed, the cards filled.</summary>
    void ShowRegexes()
    {
        EnsureRegexes();
        ApplyRegexFilter();
    }

    void ApplyRegexFilter()
    {
        if (_regexes is null) return;
        var words = SearchWords(Regexes);
        var shown = _regexes.Entries.Select(e => new RegexRow(e)).Where(r => CompendiumIndex.Matches(r.Search, words)).ToList();
        if (_regexEditorOpen && _regexEditing is { } editing && shown.FirstOrDefault(r => r.Entry.Id == editing.Id) is { } picked) picked.IsPicked = true;
        var pairs = new List<RegexPair>();
        for (var i = 0; i < shown.Count; i += 2) pairs.Add(new RegexPair(shown[i], i + 1 < shown.Count ? shown[i + 1] : null));
        RegexPairs.ItemsSource = pairs;
        // T166: compendium-lists-rise (CompendiumView.Uniques.cs); a card is known by its regex's id, as its row object is made again at every fill
        Theme.Motion.RiseNew(RegexPairs, "compendium RegexPairs", p => p is RegexPair x ? new object?[] { x.Left.Entry.Id, x.Right?.Entry.Id } : p);
        var all = _regexes.Entries.Count;
        RegexCount.Text = shown.Count == all
            ? (all == 1 ? "1 regex" : $"{all:N0} regexes")
            : $"{shown.Count:N0} of {all:N0}";
        var error = _regexes.LoadError;
        RegexReadError.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        RegexReadErrorText.Text = error is null ? "" :
            $"{RegexLibrary.FileName} could not be read, so nothing here can be saved until it is corrected - the app never writes over a file it could not read: {error}";
        RegexNewButton.IsEnabled = error is null;
        RegexEmpty.Text = all == 0 ? "No regexes yet: + New regex adds one." : "No regex matches.";
        RegexEmpty.Visibility = shown.Count == 0 && error is null ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- a click on a card copies its regex ----

    void RegexCard_Click(object sender, MouseButtonEventArgs e)
    {
        // A press on the card's pencil is the pencil's only, never also the card's copy (as the Item search list's buttons, LiveList_DoubleClick).
        for (var d = e.OriginalSource as DependencyObject; d is not null && d != sender; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase) return;
        if (sender is FrameworkElement { DataContext: RegexRow row }) CopyRegex(row);
    }

    /// <summary>
    /// The regex to the clipboard (never read from it), tried again over about 250 ms while another program holds the clipboard.
    /// CLAUDE-CHOICE(compendium-regex-copied-notice): "Copied: title" shows for 1.5 s in the list's head row, as Copy URL's "Copied" (MainWindow.LiveSearch.cs),
    /// and goes to the log, so the window's status line says it too; a failed copy says why there, in the theme's red, for 4 s | IMPLIES: no pop-up;
    /// the notice is on the tab, the status line keeps it until the next log line.
    /// </summary>
    void CopyRegex(RegexRow row) => CopyRegexText(row.Title, row.Regex);

    /// <summary>A regex to the clipboard with its notice (a card's, or the Waystone builder's).</summary>
    async void CopyRegexText(string rowTitle, string regex)
    {
        var title = rowTitle.Length > 0 ? rowTitle : "(no title)";
        if (regex.Length == 0)
        {
            ShowRegexNotice($"\"{title}\" has no regex to copy", failed: true);
            return;
        }
        // CLAUDE-CHOICE(regex-copy-check-run): Claude's check runs never write the clipboard (it is his) - the copy is logged as done | IMPLIES: in his
        // app a click or the agent's pick copies as before.
        if (TestMode)
        {
            ShowRegexNotice("Copied: " + title, failed: false);
            Log.Info($"Compendium: the regex \"{title}\" copied ({regex.Length} characters) - a check run: the clipboard left as it was");
            return;
        }
        Exception? failed = null;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (attempt > 0) await Task.Delay(60);
            try
            {
                global::System.Windows.Clipboard.SetText(regex);
                failed = null;
                break;
            }
            catch (Exception ex) { failed = ex; } // held by another program for a moment: tried again
        }
        if (failed is not null)
        {
            ShowRegexNotice("Not copied - the clipboard was busy: " + failed.Message, failed: true);
            Log.Warn($"Compendium: the regex \"{title}\" was not copied (the clipboard was busy): {failed.Message}");
            return;
        }
        ShowRegexNotice("Copied: " + title, failed: false);
        Log.Info($"Compendium: the regex \"{title}\" copied ({regex.Length} characters)");
    }

    async void ShowRegexNotice(string text, bool failed)
    {
        var version = ++_regexNoticeVersion;
        RegexNotice.Text = text;
        RegexNotice.ToolTip = text;
        RegexNotice.Foreground = (Brush)FindResource(failed ? "VerdictWorse" : "Live");
        await Task.Delay(failed ? 4000 : 1500);
        if (version == _regexNoticeVersion) RegexNotice.Text = "";
    }

    // ---- the editor ----

    void RegexNew_Click(object sender, RoutedEventArgs e) => OpenRegexEditor(null);

    void RegexEdit_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: RegexRow row }) OpenRegexEditor(row.Entry);
    }

    void OpenRegexEditor(RegexEntry? entry)
    {
        _regexEditing = entry;
        _regexEditorOpen = true;
        ClosePane(WaystoneRegexPanel, "compendium waystone regex"); // one panel on the right at a time (T166: it fades as the editor slides in over it)
        OpenPane(RegexEditorPanel);
        RegexEditorTitle.Text = entry is null ? "New regex" : "Edit regex";
        RegexTitleBox.Text = entry?.Title ?? "";
        RegexTextBox.Text = entry?.Regex ?? "";
        RegexNotesBox.Text = entry?.Notes ?? "";
        RegexDeleteButton.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
        RegexDeleteConfirm.Visibility = Visibility.Collapsed;
        var canSave = _regexes?.LoadError is null;
        RegexSaveButton.IsEnabled = RegexDeleteButton.IsEnabled = canSave;
        SetRegexEditorNote(canSave ? null : $"{RegexLibrary.FileName} could not be read, so nothing can be saved until it is corrected.");
        ShowRegexLength();
        ApplyRegexFilter(); // the card being edited shows picked
        Theme.Motion.Switched(RegexEditorPanel, "compendium regex editor", entry?.Id ?? "new");
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => RegexTitleBox.Focus());
    }

    /// <summary>
    /// CLAUDE-CHOICE(compendium-regex-editor-close): Cancel or the panel's X closes the editor without asking, what was typed dropped | IMPLIES: an
    /// unsaved change is lost on Cancel; the file is untouched.
    /// </summary>
    void CloseRegexEditor()
    {
        _regexEditing = null;
        _regexEditorOpen = false;
        // T166: the editor fades out as it was (its delete question too), then is collapsed (ClosePane, compendium-pane-close-fade)
        ClosePane(RegexEditorPanel, "compendium regex editor", () => RegexDeleteConfirm.Visibility = Visibility.Collapsed);
        ApplyRegexFilter();
    }

    void RegexCancel_Click(object sender, RoutedEventArgs e) => CloseRegexEditor();

    void RegexTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => ShowRegexLength();

    /// <summary>
    /// CLAUDE-CHOICE(compendium-regex-length-trimmed): the count under the Regex box is of the regex as it will be saved (leading and trailing spaces and
    /// line breaks not counted) | IMPLIES: the editor's count and the card's count are the same number.
    /// </summary>
    void ShowRegexLength()
    {
        var n = RegexTextBox.Text.Trim().Length;
        RegexLengthText.Text = n == 1 ? "1 character" : n.ToString("N0", CultureInfo.InvariantCulture) + " characters";
    }

    void SetRegexEditorNote(string? text)
    {
        RegexEditorNote.Text = text ?? "";
        RegexEditorNote.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// CLAUDE-CHOICE(compendium-regex-save-trim): the title, the regex and the notes are each saved trimmed of leading and trailing spaces and line
    /// breaks; nothing else is changed or checked (the game's search is not .NET's regex) | IMPLIES: a regex with a line break inside it is kept as typed.
    /// </summary>
    void RegexSave_Click(object sender, RoutedEventArgs e)
    {
        if (_regexes is null) return;
        var title = RegexTitleBox.Text.Trim();
        var regex = RegexTextBox.Text.Trim();
        var notes = RegexNotesBox.Text.Trim();
        if (title.Length == 0 || regex.Length == 0)
        {
            SetRegexEditorNote(title.Length == 0 && regex.Length == 0 ? "A title and a regex are needed to save." : title.Length == 0 ? "A title is needed to save." : "A regex is needed to save.");
            return;
        }
        if (_regexes.Save(_regexEditing?.Id, title, regex, notes) is { } error)
        {
            SetRegexEditorNote(error);
            ApplyRegexFilter(); // a file that stopped reading shows its message
            ShowRegexCount();
            return;
        }
        Log.Info($"Compendium: the regex \"{title}\" {(_regexEditing is null ? "added" : "saved")} ({regex.Length} characters)");
        CloseRegexEditor();
        ShowRegexCount();
        ShowRegexNotice("Saved: " + title, failed: false);
    }

    /// <summary>
    /// CLAUDE-CHOICE(compendium-regex-delete-confirm): Delete asks in the editor itself (a line with "Delete" and "Keep it"), not in a Windows message box
    /// (the app has none) | IMPLIES: deleting is two clicks; the file before the delete is kept as regexes.json.bak.
    /// </summary>
    void RegexDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_regexEditing is not { } entry) return;
        RegexDeleteConfirmText.Text = $"Delete \"{(entry.Title.Length > 0 ? entry.Title : "(no title)")}\"? The file before the delete is kept as {RegexLibrary.FileName}.bak.";
        RegexDeleteConfirm.Visibility = Visibility.Visible;
    }

    void RegexDeleteKeep_Click(object sender, RoutedEventArgs e) => RegexDeleteConfirm.Visibility = Visibility.Collapsed;

    void RegexDeleteYes_Click(object sender, RoutedEventArgs e)
    {
        if (_regexes is null || _regexEditing is not { } entry) return;
        if (_regexes.Delete(entry.Id) is { } error)
        {
            RegexDeleteConfirm.Visibility = Visibility.Collapsed;
            SetRegexEditorNote(error);
            ApplyRegexFilter();
            ShowRegexCount();
            return;
        }
        Log.Info($"Compendium: the regex \"{entry.Title}\" deleted");
        CloseRegexEditor();
        ShowRegexCount();
        ShowRegexNotice("Deleted: " + entry.Title, failed: false);
    }

    /// <summary>POE2PT_REGEX_EDIT, Claude's check runs only (ApplyCheckRequest): the regex of that title opened in the editor, for a picture of it.</summary>
    void OpenRegexForCheck(string title)
    {
        EnsureRegexes();
        var entry = _regexes!.Entries.FirstOrDefault(r => string.Equals(r.Title, title.Trim(), StringComparison.OrdinalIgnoreCase));
        Log.Info($"Compendium check: the regex \"{title}\" {(entry is null ? "not found" : "opened in the editor")}");
        if (entry is not null) OpenRegexEditor(entry);
    }
}
