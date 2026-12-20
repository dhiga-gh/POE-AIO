using PoE2PriceTool.Net;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// The augments the game marks socket-bound (SoulCores.IsSocketBound, GameEntry.SocketBound), and how many of an item's sockets they hold. Dillon 12-16
/// 15:26 UTC, his Khanda's two sockets holding an Iron Rune and an augment giving "Can have 1 additional Crafted Modifier" (Astrid's Creativity): "this
/// item ... doesn't actually can't achieve what you've put down here because it doesn't have two sockets. One of the things that is socket bound and takes
/// up that socket. So when it says like 2 greater iron runes, I physically can't put those in. I can put one in, but I can't put the second one in."
/// A listing's or a stash item's sockets name what sits in them; a copied item's do not, only the lines they give.
/// CLAUDE-CHOICE(bound-by-own-line): a copied item's socket counts as bound only by a line no ordinary augment of its class gives (an ordinary one's line,
/// "+10 to maximum Life", could be either), and an augment's several lines count once | IMPLIES: a copied item with a bound augment that gives only
/// ordinary lines is still counted with all its sockets.
/// </summary>
public sealed partial class GameModCatalogue
{
    HashSet<string>? _boundNames;
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, HashSet<string>>> _boundLines = new(StringComparer.Ordinal);

    /// <summary>How many of the item's sockets hold a socket-bound augment.</summary>
    public int BoundSockets(TradeItem item)
    {
        if (item.Sockets <= 0) return 0;
        _boundNames ??= Data.Entries.Where(x => x.SocketBound).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_boundNames.Count == 0) return 0;
        if (item.Socketed.Any(s => s.Name.Length > 0)) return Math.Min(item.Sockets, item.Socketed.Count(s => _boundNames.Contains(s.Name)));
        if (!item.RuneLines.Any() || Base(item.BaseType) is not { } at) return 0;
        var lines = _boundLines.GetOrAdd(at.Class.Id, _ => BoundLines(at.Class));
        // Each line's possible augments; lines that can come from one augment count as that one.
        var counted = new List<HashSet<string>>();
        foreach (var mod in item.RuneLines)
        {
            if (!(mod.StatId is not null && lines.TryGetValue(mod.StatKey, out var from)) && !lines.TryGetValue(LineKey(mod.Text), out from)) continue;
            if (counted.FirstOrDefault(c => c.Overlaps(from)) is { } same) same.IntersectWith(from);
            else counted.Add([.. from]);
        }
        return Math.Min(item.Sockets, counted.Count);
    }

    /// <summary>The lines only socket-bound augments give on a class - by stat key and by text - with the augments that give each.</summary>
    Dictionary<string, HashSet<string>> BoundLines(GameClass c)
    {
        static IEnumerable<string> Keys(GameLine l) =>
            l.TradeIds.Select(id => id[(id.IndexOf('.') + 1)..]).Append(LineKey(l.Text)).Distinct(StringComparer.Ordinal);
        var entries = c.Augments.Select(id => _entries.GetValueOrDefault(id)).OfType<GameEntry>().ToList();
        var ordinary = entries.Where(x => !x.SocketBound).SelectMany(x => x.Lines).SelectMany(Keys).ToHashSet(StringComparer.Ordinal);
        var bound = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var entry in entries.Where(x => x.SocketBound))
            foreach (var line in entry.Lines)
            {
                var keys = Keys(line).ToList();
                if (keys.Any(ordinary.Contains)) continue;
                foreach (var key in keys) (bound.TryGetValue(key, out var names) ? names : bound[key] = []).Add(entry.Name);
            }
        return bound;
    }

    static string LineKey(string text) => "text:" + HashText(text);
}
