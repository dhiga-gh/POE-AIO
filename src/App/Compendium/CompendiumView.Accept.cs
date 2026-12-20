using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PoE2PriceTool.GameFiles;

namespace PoE2PriceTool.App.Compendium;

/// <summary>
/// The accept line (the review of 12-06, T3 finding 6): a set held back by GAME DATA SHRANK (its last file stays, the manifest's key is left empty, so
/// every open builds again) gets a line under the head row - "The game's &lt;set&gt; shrank from N to M - keep the old file / accept the new" - with
/// "Keep the old file" and "Accept the new". Accept is the command line's "game-data --accept" for that set (GameData.AcceptAsync); the Compendium then
/// shows the new build. Keep is remembered in the manifest for these game files (GameData.KeepAsync, CLAUDE-CHOICE keep-remembered there): the line is
/// not shown again and nothing is rebuilt until the game's files change; "game-data --accept" still takes the new build.
/// CLAUDE-CHOICE(accept-line-in-code): the line is made here and put into the card's DockPanel under the head row, with the theme's Glass, Outline,
/// PrimaryButton and CompactButton - CompendiumView.xaml is left as it is | IMPLIES: the line follows the theme's brushes; it is not in the design's
/// pictures (14 / 14b-d), which show no held-back set.
/// </summary>
public partial class CompendiumView
{
    GameInstall? _game;
    StackPanel? _shrunkLines;
    bool _checkAccepted;

    /// <summary>A line for each set the last build held back (the manifest's Shrank); none when nothing shrank.</summary>
    void ShowShrunk(GameDataSet? set)
    {
        var shrank = set?.Manifest?.Shrank ?? [];
        if (_shrunkLines is null)
        {
            if (shrank.Count == 0 || SourceText.Parent is not FrameworkElement { Parent: DockPanel card } head) return;
            _shrunkLines = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(_shrunkLines, Dock.Top);
            card.Children.Insert(card.Children.IndexOf(head) + 1, _shrunkLines);
        }
        _shrunkLines.Children.Clear();
        foreach (var name in GameData.Names.Where(shrank.ContainsKey))
            _shrunkLines.Children.Add(ShrunkLine(name, shrank[name]));
        _shrunkLines.Visibility = _shrunkLines.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // POE2PT_COMPENDIUM_ACCEPT=<set>, Claude's check runs only (TestMode): presses that line's Accept once.
        if (TestMode && !_checkAccepted && Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_ACCEPT") is { Length: > 0 } accept && shrank.ContainsKey(accept))
        {
            _checkAccepted = true;
            Log.Info("Compendium check request: accept " + accept);
            _ = Accept(accept, null);
        }
        // POE2PT_COMPENDIUM_KEEP=<set>, check runs only: presses that line's "Keep the old file".
        if (TestMode && Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM_KEEP") is { Length: > 0 } keepSet &&
            _shrunkLines.Children.OfType<Border>().FirstOrDefault(b => Equals(b.Tag, keepSet)) is { } keepLine)
        {
            Log.Info("Compendium check request: keep " + keepSet);
            _ = Keep(keepSet, keepLine);
        }
    }

    Border ShrunkLine(string name, ShrankRows rows)
    {
        var text = new TextBlock
        {
            Text = string.Format(CultureInfo.InvariantCulture, "The game's {0} shrank from {1:N0} to {2:N0} - keep the old file / accept the new", name, rows.Was, rows.Now),
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (System.Windows.Media.Brush)FindResource("OnSurface"),
            ToolTip = $"The game's files now give {rows.Now:N0} {name} where data/game's file has {rows.Was:N0} - more than a fifth fewer, so the new build was " +
                      "not written (GAME DATA SHRANK). Keep the old file if this looks like a reading fault; accept the new if the patch really removed them.",
        };
        var keep = new Button { Content = "Keep the old file", Style = (Style)FindResource("CompactButton"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var accept = new Button { Content = "Accept the new", Style = (Style)FindResource("PrimaryButton"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(accept, Dock.Right);
        DockPanel.SetDock(keep, Dock.Right);
        row.Children.Add(accept);
        row.Children.Add(keep);
        row.Children.Add(text);
        var line = new Border
        {
            Background = (System.Windows.Media.Brush)FindResource("Glass"), BorderBrush = (System.Windows.Media.Brush)FindResource("Outline"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 8, 8), Margin = new Thickness(0, 0, 0, 6),
            Child = row, Tag = name,
        };
        keep.Click += (_, _) => _ = Keep(name, line);
        accept.Click += (_, _) => _ = Accept(name, text);
        return line;
    }

    async Task Keep(string name, Border line)
    {
        _shrunkLines!.Children.Remove(line);
        if (_shrunkLines.Children.Count == 0) _shrunkLines.Visibility = Visibility.Collapsed;
        try { await GameData.KeepAsync(name); }
        catch (Exception ex) { Log.Error("Compendium", $"the keep of the game's {name} not remembered", ex); }
    }

    async Task Accept(string name, TextBlock? text)
    {
        if (_shrunkLines != null)
            foreach (var b in _shrunkLines.Children.OfType<Border>().Where(b => Equals(b.Tag, name)).Select(b => b.Child).OfType<DockPanel>().SelectMany(p => p.Children.OfType<Button>()))
                b.IsEnabled = false;
        if (text != null) text.Text = $"Building the game's {name} again and writing it (about 6 s) ...";
        try
        {
            _game ??= await Task.Run(FindGame); // a click while the open's check (ShowHeldThenCheckAsync) is still looking for the game
            var set = await GameData.AcceptAsync(_game, name);
            var written = set?.Manifest is { } m && !m.Shrank.ContainsKey(name);
            Log.Info($"Compendium: the game's {name} - " + (written ? "the new build accepted and written." : "not written (see the log line above)."));
            if (set != null)
            {
                _index = await Task.Run(() => CompendiumIndex.Build(set));
                ShowIndex();
            }
            ShowShrunk(set);
        }
        catch (Exception ex)
        {
            Log.Error("Compendium", $"the game's {name} not accepted", ex);
            if (text != null) text.Text = $"The game's {name} was not accepted: {ex.Message}";
        }
    }
}
