using System.Text;
using System.Text.Json;

namespace PoE2PriceTool.Config;

/// <summary>
/// One entry of a JSON file's top-level list added, changed or taken out, with every other byte of the file kept as it was - its comments (his notes and
/// quotes beside and between the entries), the other entries as he wrote them, its line ends and its byte order mark. The agent's json_update (Dillon
/// 12-06 17:50: "Go ahead and update JSONs") uses it, so a file he edits by hand is never written over whole.
/// - Add: the new entry goes after the list's last entry.
/// - Remove: only the entry's own text and the one comma that joins it go (and its line, when the entry is alone on its lines); a comment before or
///   after it stays where it is. An entry that holds a comment inside it is not taken out (the notes would go with it).
/// - Update: each field given has only its value's text replaced in place (as HeaderConfig.WriteFields does for header.json's top-level fields); a field
///   not in the entry is added after its last field. A value that holds a comment is not replaced. The entry is never parsed and written again whole.
/// </summary>
public static class JsonEntryEdit
{
    /// <summary>An entry's place in the file (byte offsets: its first byte, one past its last) and its JSON.</summary>
    public sealed record Entry(int From, int To, JsonElement Value);

    static readonly JsonReaderOptions ReaderOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    static readonly JsonDocumentOptions DocumentOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    static int Bom(byte[] file) => file.Length >= 3 && file[0] == 0xEF && file[1] == 0xBB && file[2] == 0xBF ? 3 : 0;
    static string Newline(byte[] file) => Array.IndexOf(file, (byte)'\r') >= 0 ? "\r\n" : "\n";

    /// <summary>
    /// Adds <paramref name="newJson"/> after the list's last entry (no entry may be picked: the caller checked), or takes out the entry
    /// <paramref name="isEntry"/> picks (newJson null). Throws InvalidDataException when the file is not a JSON object, has no such list, the entry to
    /// take out is not there or holds a comment, or the commas are not where a list has them; the caller reads the result back before it writes.
    /// </summary>
    public static byte[] Apply(byte[] file, string list, Func<JsonElement, bool> isEntry, string? newJson, out string done)
    {
        var (open, close, entries) = Find(file, Bom(file), list);
        var newline = Newline(file);
        var hit = entries.FindIndex(e => isEntry(e.Value));
        var result = file.ToList();

        if (newJson is not null)
        {
            if (hit >= 0) throw new InvalidDataException($"\"{list}\" already has that entry");
            string text;
            int at;
            if (entries.Count > 0)
            {
                var last = entries[^1];
                var indent = IndentAt(file, last.From);
                (at, text) = (last.To, "," + newline + indent + Indented(newJson, indent, newline));
            }
            else
            {
                var indent = IndentAt(file, open) + "  ";
                (at, text) = (open + 1, newline + indent + Indented(newJson, indent, newline) + newline + IndentAt(file, open));
                // An empty list "[ ]": what was between the brackets (spaces only, nothing else can be there) is replaced.
                result.RemoveRange(open + 1, close - open - 1);
            }
            result.InsertRange(at, Encoding.UTF8.GetBytes(text));
            done = "added";
            return [.. result];
        }

        if (hit < 0) throw new InvalidDataException($"\"{list}\" has no such entry to take out");
        var e = entries[hit];
        if (HasComment(file, e.From, e.To))
            throw new InvalidDataException("the entry holds notes (a // comment) inside it, which would go with it: take it out by hand");
        var cuts = new List<(int From, int To)>();
        if (hit + 1 < entries.Count)
        {
            // The entry and the comma after it (the comma must follow it directly, spaces and line ends aside).
            var comma = SkipSpace(file, e.To);
            if (comma >= file.Length || file[comma] != ',') throw new InvalidDataException("the comma after the entry is not where a list has it");
            cuts.Add(WholeLines(file, e.From, comma + 1));
        }
        else if (hit > 0)
        {
            // The last entry: the comma after the one before it, and the entry.
            var comma = SkipSpace(file, entries[hit - 1].To);
            if (comma >= file.Length || file[comma] != ',') throw new InvalidDataException("the comma before the entry is not where a list has it");
            cuts.Add(WholeLines(file, e.From, e.To));
            cuts.Add((comma, comma + 1));
        }
        else cuts.Add(WholeLines(file, e.From, e.To));
        foreach (var (from, to) in cuts.OrderByDescending(c => c.From)) result.RemoveRange(from, to - from);
        done = "taken out";
        return [.. result];
    }

    /// <summary>
    /// The entry <paramref name="isEntry"/> picks, each field in <paramref name="fields"/> set to its JSON in place: a field there has only its value's
    /// text replaced (indented as its line is), a field not there is added after the entry's last field. Throws InvalidDataException when the entry is
    /// not there, is not an object, has no field to add after, or a value to replace holds a comment.
    /// </summary>
    public static byte[] Update(byte[] file, string list, Func<JsonElement, bool> isEntry, IReadOnlyList<(string Name, string Json)> fields, out string done)
    {
        var (_, _, entries) = Find(file, Bom(file), list);
        var newline = Newline(file);
        var e = entries.FirstOrDefault(x => isEntry(x.Value)) ?? throw new InvalidDataException($"\"{list}\" has no such entry");
        if (e.Value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("the entry is not an object");

        // The entry's own fields: where each name and value is.
        var found = new Dictionary<string, (int NameAt, int From, int To)>(StringComparer.OrdinalIgnoreCase);
        var lastEnd = -1;
        var reader = new Utf8JsonReader(file.AsSpan(e.From, e.To - e.From), ReaderOptions);
        reader.Read(); // the entry's {
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1) continue;
            var name = reader.GetString() ?? "";
            var nameAt = e.From + (int)reader.TokenStartIndex;
            reader.Read();
            var from = e.From + (int)reader.TokenStartIndex;
            if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject) reader.Skip();
            var to = e.From + (int)reader.BytesConsumed;
            found.TryAdd(name, (nameAt, from, to));
            lastEnd = to;
        }

        var edits = new List<(int From, int To, string Text)>();
        var added = new StringBuilder();
        var fieldIndent = found.Count > 0 ? IndentAt(file, found.Values.Min(f => f.NameAt)) : "";
        foreach (var (name, json) in fields)
        {
            if (found.TryGetValue(name, out var f))
            {
                if (HasComment(file, f.From, f.To))
                    throw new InvalidDataException($"the entry's \"{name}\" holds notes (a // comment) inside it, which a new value would lose: change it by hand");
                edits.Add((f.From, f.To, Indented(json, IndentAt(file, f.NameAt), newline)));
            }
            else
            {
                if (found.Count == 0) throw new InvalidDataException("the entry has no field to add after: change it by hand");
                added.Append("," + newline + fieldIndent + JsonSerializer.Serialize(name) + ": " + Indented(json, fieldIndent, newline));
            }
        }
        if (added.Length > 0)
        {
            // A note on the last field's own line ("value // note", or "value, // note" with a comma he left) stays with that field: the fields added go
            // after the note, at the line's end, with the one comma they need right after the value.
            var lineEnd = Array.IndexOf(file, (byte)'\n', lastEnd);
            if (lineEnd < 0) lineEnd = file.Length;
            if (lineEnd > lastEnd && file[lineEnd - 1] == (byte)'\r') lineEnd--;
            var rest = Encoding.UTF8.GetString(file, lastEnd, lineEnd - lastEnd).TrimStart(' ', '\t');
            var hasComma = rest.StartsWith(',');
            var afterComma = hasComma ? rest[1..].TrimStart(' ', '\t') : rest;
            if (afterComma.StartsWith("//", StringComparison.Ordinal) && lineEnd <= e.To)
            {
                if (!hasComma) edits.Add((lastEnd, lastEnd, ","));
                edits.Add((lineEnd, lineEnd, added.ToString()[1..]));
            }
            else if (hasComma && afterComma.Length == 0 && lineEnd <= e.To)
                edits.Add((lineEnd, lineEnd, added.ToString()[1..])); // a trailing comma already there: the new fields after it
            else edits.Add((lastEnd, lastEnd, added.ToString()));
        }
        var result = file.ToList();
        // From the end back, so each edit's offsets are still the file's; the fields added (at the last value's end) before that value is replaced.
        foreach (var (from, to, text) in edits.OrderByDescending(x => x.From).ThenByDescending(x => x.To == x.From))
        {
            result.RemoveRange(from, to - from);
            result.InsertRange(from, Encoding.UTF8.GetBytes(text));
        }
        done = "changed";
        return [.. result];
    }

    /// <summary>The top-level list's brackets and its entries.</summary>
    public static (int Open, int Close, List<Entry> Entries) Find(byte[] file, int bom, string list)
    {
        var reader = new Utf8JsonReader(file.AsSpan(bom), ReaderOptions);
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new InvalidDataException("the file is not a JSON object");
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1) continue;
                var name = reader.GetString();
                reader.Read();
                if (!string.Equals(name, list, StringComparison.OrdinalIgnoreCase))
                {
                    if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject) reader.Skip();
                    continue;
                }
                if (reader.TokenType != JsonTokenType.StartArray) throw new InvalidDataException($"\"{list}\" is not a list");
                var open = bom + (int)reader.TokenStartIndex;
                var entries = new List<Entry>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    var from = bom + (int)reader.TokenStartIndex;
                    if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject) reader.Skip();
                    var to = bom + (int)reader.BytesConsumed;
                    using var doc = JsonDocument.Parse(file.AsMemory(from, to - from), DocumentOptions);
                    entries.Add(new Entry(from, to, doc.RootElement.Clone()));
                }
                return (open, bom + (int)reader.TokenStartIndex, entries);
            }
        }
        catch (JsonException ex) { throw new InvalidDataException("the file has a mistake: " + ex.Message, ex); }
        throw new InvalidDataException($"the file has no \"{list}\" list");
    }

    /// <summary>True when the bytes from..to (one JSON value) hold a // or /* */ comment.</summary>
    public static bool HasComment(byte[] file, int from, int to)
    {
        var reader = new Utf8JsonReader(file.AsSpan(from, to - from), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow, AllowTrailingCommas = true });
        try
        {
            while (reader.Read())
                if (reader.TokenType == JsonTokenType.Comment) return true;
        }
        catch (JsonException) { return true; } // not readable alone: treated as holding something that must not be lost
        return false;
    }

    /// <summary>The first byte at or after `at` that is not a space, a tab or a line end.</summary>
    static int SkipSpace(byte[] file, int at)
    {
        while (at < file.Length && file[at] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') at++;
        return at;
    }

    /// <summary>from..to widened to whole lines when nothing else is on them (spaces aside): the line's indent before and the line end after go too.</summary>
    static (int From, int To) WholeLines(byte[] file, int from, int to)
    {
        var start = from;
        while (start > 0 && file[start - 1] is (byte)' ' or (byte)'\t') start--;
        if (start > 0 && file[start - 1] != (byte)'\n') return (from, to);
        var end = to;
        while (end < file.Length && file[end] is (byte)' ' or (byte)'\t') end++;
        if (end < file.Length && file[end] == (byte)'\r') end++;
        if (end < file.Length && file[end] == (byte)'\n') return (start, end + 1);
        return (from, to);
    }

    static string IndentAt(byte[] file, int at)
    {
        var lineStart = Array.LastIndexOf(file, (byte)'\n', Math.Max(0, at - 1)) + 1;
        var indent = Encoding.UTF8.GetString(file, lineStart, Math.Max(0, at - lineStart));
        return indent.All(c => c is ' ' or '\t') ? indent : "    ";
    }

    static string Indented(string json, string indent, string newline) =>
        string.Join(newline + indent, json.Replace("\r\n", "\n").Split('\n'));
}
