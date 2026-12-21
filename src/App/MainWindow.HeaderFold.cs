using System.IO;
using System.Windows;

namespace PoE2PriceTool.App;

/// <summary>
/// Round 99: the price tiles folded into one thin line and back. Dillon 12-21 18:54 UTC: "Something else I'd love to put in this top section actually
/// too is like a minimize button for the trades here and the prices if you want to just, if like we can collapse it into like a really skinny line.
/// Might be a bit easier."
/// The Fold button under Edit prices folds the tiles' row (HeaderTilesRow) and shows HeaderSlim, the same tiles in one thin line (each its picture,
/// its figure and its change); the button at the thin line's right end brings the tiles back. Kept in settings.json (HeaderFolded), so the app opens
/// as it was left.
/// </summary>
public partial class MainWindow
{
    /// <summary>Either fold button: the tiles fold into the thin line, or come back; saved at once.</summary>
    void HeaderFold_Click(object sender, RoutedEventArgs args)
    {
        var folded = !_e.Settings.HeaderFolded;
        _e.Settings.HeaderFolded = folded;
        try { _e.SaveSettings(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Header: settings.json was not saved, the fold holds until the app closes: " + ex.Message);
        }
        ShowHeaderFold();
        Log.Info(folded ? "Header: the price tiles folded into one thin line." : "Header: the price tiles shown again.");
    }

    /// <summary>
    /// The tiles' row or the thin line, as settings.json says: animated once the window is up (Theme.Motion.Fold), at once before it (Fold is
    /// instant on an element not yet loaded, and in Performance mode).
    /// </summary>
    void ShowHeaderFold()
    {
        var folded = _e.Settings.HeaderFolded;
        Theme.Motion.Fold(HeaderTilesRow, show: !folded);
        Theme.Motion.Fold(HeaderSlim, show: folded);
    }
}
