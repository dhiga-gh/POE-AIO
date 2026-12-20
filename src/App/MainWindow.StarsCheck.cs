using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PoE2PriceTool.App.Compendium;
using PoE2PriceTool.Config;

namespace PoE2PriceTool.App;

/// <summary>
/// CLAUDE-CHOICE(star-check): Claude's check run of T89 (the Compendium's card stars), TestMode only and only with POE2PT_STAR_CHECK=&lt;a line a
/// Compendium card stars&gt;|&lt;a line the price check stars&gt;[|&lt;picture path&gt;] - started by the Compendium's first class shown (with
/// POE2PT_COMPENDIUM=modifiers:&lt;class&gt;) and POE2PT_CHECK_FIXTURE's item on the price check page. Every two seconds one step, each logged as
/// "Star check ...": the first line's card star clicked as his mouse does; the price check's next drawing of the item; the second line's star clicked on
/// the price check page; the Compendium again; "Every modifier"; the class again and its picture; the window closes | IMPLIES: nothing in his app (his
/// app is never TestMode); it writes the check copy's stars.json (POE2PT_CONFIG), never his.
/// </summary>
public partial class MainWindow
{
    internal void StartStarCheck(CompendiumView view)
    {
        if (!TestMode || Environment.GetEnvironmentVariable("POE2PT_STAR_CHECK") is not { Length: > 0 } ask) return;
        var parts = ask.Split('|');
        if (parts.Length < 2) { Log.Info("Star check: POE2PT_STAR_CHECK needs <card line>|<price check line>[|<picture>]"); return; }
        string cardLine = parts[0].Trim(), checkLine = parts[1].Trim(), picture = parts.Length > 2 ? parts[2].Trim() : "";
        var className = (Environment.GetEnvironmentVariable("POE2PT_COMPENDIUM") ?? "").Split(':').ElementAtOrDefault(1) ?? "";
        var step = 0;
        var waits = 0;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        void Say(string words) => Log.Info("Star check " + words);
        timer.Tick += (_, _) =>
        {
            try
            {
                switch (step)
                {
                    case 0:
                        if (view.CheckStarState(cardLine) is null || _checks.Count == 0)
                        {
                            if (++waits < 60) return;
                            Say($"stopped: not ready after {waits * 2} s (cards with stars: {view.CheckStarState(cardLine) is not null}, price checks: {_checks.Count})");
                            timer.Stop();
                            Close();
                            return;
                        }
                        Say($"0 before: {view.CheckStarState(cardLine)} | {view.CheckStarState(checkLine)} | stars.json: {FileStar(cardLine)}; {FileStar(checkLine)}");
                        Say("1 bring the card in view: " + view.CheckStarBringIntoView(cardLine));
                        break;
                    case 1:
                        Say("1 click the card's star in the Compendium: " + view.CheckStarClick(cardLine));
                        break;
                    case 2:
                        Say($"1 after: {view.CheckStarState(cardLine)} | stars.json: {FileStar(cardLine)}");
                        Pages.SelectedItem = PriceCheckPage;
                        // The price check's next drawing of the item (as a new check or picking it again draws it): its stars as StarsOn reads them now.
                        ShowCheck(CheckList.SelectedItem as CheckEntry ?? _checks[0]);
                        break;
                    case 3:
                        Say("2 the price check page drawn again: " + PageStars());
                        Say("3 click the price check line's star: " + ClickPageStar(checkLine));
                        break;
                    case 4:
                        Say($"3 after: page {PageStars()} | stars.json: {FileStar(checkLine)}");
                        Pages.SelectedItem = CompendiumPage;
                        break;
                    case 5:
                        Say($"3 the Compendium shown again: {view.CheckStarState(checkLine)} | {view.CheckStarState(cardLine)}");
                        Say("3 bring the card in view: " + view.CheckStarBringIntoView(checkLine));
                        break;
                    case 6:
                        Say("3 drawn: " + view.CheckStarState(checkLine));
                        view.CheckPickClass("Every modifier");
                        break;
                    case 7:
                        Say($"4 Every modifier: {view.CheckStarCount()} | {view.CheckStarState(cardLine)}");
                        view.CheckPickClass(className);
                        break;
                    case 8:
                        Say($"5 {view.CheckStarCount()} | {view.CheckStarState(cardLine)} | {view.CheckStarState(checkLine)}");
                        if (picture.Length > 0) Shot(picture);
                        break;
                    default:
                        timer.Stop();
                        Say("done");
                        Close();
                        return;
                }
                step++;
            }
            catch (Exception ex)
            {
                timer.Stop();
                Log.Error("star check", $"the star check stopped at step {step}", ex);
                Close();
            }
        };
        timer.Start();
        Say($"started: card line \"{cardLine}\", price check line \"{checkLine}\", class \"{className}\"");
    }

    /// <summary>The star buttons drawn on the price check page now, by their UI Automation names ("Star gold: # to maximum Life").</summary>
    string PageStars()
    {
        var names = StarButtonsOn(CheckDetail).Select(b => AutomationProperties.GetName(b)).ToList();
        return names.Count == 0 ? "no star button" : string.Join("; ", names);
    }

    string ClickPageStar(string line)
    {
        var key = ModCategories.Key(line);
        var button = StarButtonsOn(CheckDetail).FirstOrDefault(b => AutomationProperties.GetName(b) is { } n && n.IndexOf(':') is var at and > 0
                                                                     && ModCategories.Key(n[(at + 1)..]) == key);
        if (button is null) return "no star button for that line";
        var before = button.Tag as string;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return $"clicked ({before} -> next)";
    }

    static IEnumerable<Button> StarButtonsOn(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Button b && AutomationProperties.GetName(b) is { } n && n.StartsWith("Star ", StringComparison.Ordinal)) yield return b;
            foreach (var deeper in StarButtonsOn(child)) yield return deeper;
        }
    }

    /// <summary>The line's entries in the check copy's stars.json as the file holds them now (read from the disk, not the app's memory).</summary>
    static string FileStar(string line)
    {
        var path = Paths.Config(Stars.FileName);
        if (!File.Exists(path)) return $"no {Stars.FileName}";
        var file = JsonSerializer.Deserialize<StarsFile>(File.ReadAllText(path), ConfigStore.Options) ?? new StarsFile();
        var key = ModCategories.Key(line);
        var hits = file.Stars.Where(x => ModCategories.Key(x.Text) == key).Select(x => $"{x.ItemClass}=\"{x.Text}\":{x.Star}").ToList();
        return $"\"{line}\" " + (hits.Count == 0 ? "no entry" : string.Join(", ", hits)) + $" ({file.Stars.Count} entries, {path})";
    }
}
