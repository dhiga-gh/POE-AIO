using System.Diagnostics;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// Check runs only (TestMode): the watch itself, its own thread and its own pace, over pictures and a mouse that only exist here. Round 65: his first minutes with
/// the hover's change showed pages seen and lost in the same second, and the checks until then tried the eye, not the watch.
/// </summary>
static class WaystoneTabWatcherCheck
{
    sealed class Scene(int gameHeight) : WatchEyes
    {
        public volatile GrayImage? Picture;
        public volatile Func<double, (double X, double Y)>? At;
        public volatile bool Down, Away;
        readonly Stopwatch _clock = Stopwatch.StartNew();
        public override (int X, int Y, int Width, int Height)? Game() => Away ? null : (0, 0, gameHeight * 16 / 9, gameHeight);
        public override (int X, int Y, bool Down) Mouse() => At?.Invoke(_clock.Elapsed.TotalSeconds) is { } at ? ((int)at.X, (int)at.Y, Down) : (gameHeight * 16 / 9 - 5, 5, Down);
        public override GrayImage Take(int left, int top, int width, int height)
        {
            var to = new byte[width * height];
            if (Picture is { } from)
                for (var y = Math.Max(0, -top); y < height && top + y < from.Height; y++)
                {
                    int x = Math.Max(0, left), n = Math.Min(from.Width, left + width) - x;
                    if (n > 0) Array.Copy(from.Pixels, (top + y) * from.Width + x, to, y * width + x - left, n);
                }
            return new GrayImage(to, width, height);
        }
    }

    /// <summary>The page opened, the mouse beside it, on its slots, with an item's box, the box gone, the page closed, opened again, another window in front.
    /// Says for each stretch whether the page was lost and how soon it was known.</summary>
    public static IEnumerable<(bool Ok, string Said)> Run(GrayImage page, GrayImage boxed, int gameHeight, TabSight bare)
    {
        var scene = new Scene(gameHeight);
        var seen = new List<(double At, TabSight? Sight)>();
        var clock = Stopwatch.StartNew();
        using var watch = new WaystoneTabWatcher(s => { lock (seen) seen.Add((clock.Elapsed.TotalMilliseconds, s)); }, () => null, () => scene);
        watch.Start();
        var s = gameHeight / 1440.0;
        (double X, double Y) Slot(double c, double r) => ((bare.Place.X + (c + 0.5) * bare.Place.Pitch) * s, (bare.Place.Y + (r + 0.5) * bare.Place.Pitch) * s);
        (double X, double Y) beside = (bare.Place.X * s + 12.5 * bare.Place.Pitch * s, bare.Place.Y * s - 100 * s);
        var rows = PageLayout.Of(bare.Kind).Rows;

        (bool, string) Stretch(string what, int ms, bool open, Action set, int within = 900)
        {
            set();
            var from = clock.Elapsed.TotalMilliseconds;
            Thread.Sleep(ms);
            (double At, TabSight? Sight)[] now;
            lock (seen) now = seen.Where(x => x.At >= from).ToArray();
            bool Right((double, TabSight? Sight) x) => open ? x.Sight?.Kind == bare.Kind && (x.Sight.Tier == bare.Tier && x.Sight.Page == bare.Page || x.Sight.HeadHidden) : x.Sight is null;
            var first = now.FirstOrDefault(Right).At - from; // the first right one
            var wrong = now.Count(x => !Right(x) && x.At - from > within);
            var last = now.Length == 0 ? (bool?)null : now[^1].Sight is not null;
            lock (seen) last ??= seen.Count > 0 && seen[^1].Sight is not null;
            var flips = now.Zip(now.Skip(1)).Count(p => p.First.Sight is null != p.Second.Sight is null);
            var ok = last == open && wrong == 0 && flips <= (open == true ? 0 : 1);
            return (ok, $"{what}: {(last == true ? "open" : "closed")}, {now.Length} looks told{(now.Any(Right) ? $", the first right one after {first:0} ms" : "")}, {wrong} wrong, {flips} flips{(ok ? "" : "; " + string.Join(" | ", now.Take(6).Select(x => $"{x.At - from:0} {x.Sight?.Kind.ToString() ?? "none"} {x.Sight?.Said}")))}");
        }

        yield return Stretch("no page", 700, false, () => { });
        yield return Stretch("the page opens, the mouse far from it", 2500, true, () => scene.Picture = page);
        yield return Stretch("the mouse moves beside it", 1500, true, () => scene.At = t => (beside.X + 40 * Math.Sin(t * 5), beside.Y));
        yield return Stretch("the mouse moves over the slots, no box", 2000, true, () => scene.At = t => Slot(5.5 + 5 * Math.Sin(t * 2), rows / 2.0 - 0.5 + (rows / 2.0 - 1) * Math.Sin(t * 3)));
        yield return Stretch("the mouse rests on an item, its box up", 2500, true, () => { scene.At = _ => Slot(0, 4); scene.Picture = boxed; });
        yield return Stretch("the box goes and comes six times", 2400, true, () => { scene.At = t => { scene.Picture = (int)(t * 2.5) % 2 == 0 ? page : boxed; return Slot(0, 4 + (int)(t * 2.5) % 2); }; });
        yield return Stretch("the box up, the mouse already beside the page", 700, true, () => { scene.At = _ => beside; scene.Picture = boxed; });
        yield return Stretch("the box gone", 1000, true, () => scene.Picture = page);
        yield return Stretch("a press on a slot", 600, true, () => { scene.At = _ => Slot(0, 4); scene.Down = true; });
        yield return Stretch("the page closes", 1200, false, () => { scene.Down = false; scene.At = _ => beside; scene.Picture = null; });
        yield return Stretch("it opens with the mouse on a slot, the box up after a moment", 2500, true, () => { var up = clock.Elapsed.TotalSeconds; scene.Picture = page; scene.At = _ => { if (clock.Elapsed.TotalSeconds - up > 0.8) scene.Picture = boxed; return Slot(0, 4); }; });
        yield return Stretch("it closes with the mouse on a slot", 1200, false, () => { scene.At = _ => Slot(0, 4); scene.Picture = null; });
        yield return Stretch("it opens again", 1200, true, () => scene.Picture = page);
        yield return Stretch("another window in front", 800, false, () => scene.Away = true);
        yield return Stretch("the game in front again", 1200, true, () => scene.Away = false);
    }
}
