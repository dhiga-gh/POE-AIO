using System.Globalization;
using System.Text.RegularExpressions;

namespace PoE2PriceTool.Filters;

/// <summary>One condition of a rule: ItemLevel &gt;= 81, BaseType == "Khanda" "Tyrant Blade".</summary>
public sealed class FilterCondition(string key, string op, string[] values)
{
    public string Key { get; } = key;
    public string Op { get; } = op;
    public string[] Values { get; } = values;
    /// <summary>The first value as a number (ItemLevel, Quality, Sockets), NaN when it is not one.</summary>
    public double Number { get; } = values.Length > 0 && double.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : double.NaN;
    /// <summary>The values as a set, for the long name lists.</summary>
    public HashSet<string> Set => _set ??= new HashSet<string>(Values, StringComparer.Ordinal);
    HashSet<string>? _set;
}

/// <summary>
/// One Show / Hide rule of a filter file. A rule switched off (every line of it behind a "#") is kept too: FilterBlade writes a tier he switched off that way,
/// and its colours are still the tier's look.
/// </summary>
public sealed class FilterRule
{
    /// <summary>Its place among the file's rules (switched-off ones counted), from 0.</summary>
    public int Index { get; init; }
    /// <summary>The line its Show / Hide stands on and the last line of it, from 0.</summary>
    public int FirstLine { get; init; }
    public int LastLine { get; set; }
    public bool On { get; init; }
    public bool Hides { get; init; }
    /// <summary>NeverSink's tags on the rule's first line: $type-&gt;currency-&gt;essence $tier-&gt;s; empty in a filter that has none.</summary>
    public string Type { get; init; } = "";
    public string Tier { get; init; } = "";
    public List<FilterCondition> Conditions { get; } = [];
    /// <summary>What it does: SetTextColor -&gt; "255 0 0 255", Continue -&gt; "".</summary>
    public Dictionary<string, string> Actions { get; } = new(StringComparer.Ordinal);
    /// <summary>The rule styles the drop and the rules after it still count (NeverSink's decorators).</summary>
    public bool Continues => Actions.ContainsKey("Continue");
    public FilterCondition? Condition(string key) => Conditions.FirstOrDefault(c => c.Key == key);
    /// <summary>"currency/a", as the checks print it.</summary>
    public string Tag => Type.Length > 0 ? $"{Type}/{Tier}" : $"line {FirstLine + 1}";
}

/// <summary>
/// A loot filter file read without losing a byte: its lines as they stand, and its rules. Dillon 12-17 03:03 UTC: "Let's go ahead and scrape it and make our
/// own ... there needs to be a bit of a user interface from like what we do from setting it to what is processed to what is actually put in the filter".
/// This is the last of those three: what is actually in the file.
/// </summary>
public sealed partial class FilterFile
{
    public required string Name { get; init; }
    public required IReadOnlyList<string> Lines { get; init; }
    /// <summary>The file's own line ends (FilterBlade's are CRLF, NeverSink's on GitHub LF).</summary>
    public required string NewLine { get; init; }
    public required IReadOnlyList<FilterRule> Rules { get; init; }

    public string Text => string.Join(NewLine, Lines);

    /// <summary>The words that are actions; every other word in a rule is a condition.</summary>
    static readonly HashSet<string> ActionWords = new(StringComparer.Ordinal)
    {
        "SetTextColor", "SetBorderColor", "SetBackgroundColor", "SetFontSize", "PlayAlertSound", "PlayAlertSoundPositional", "CustomAlertSound",
        "CustomAlertSoundOptional", "DisableDropSound", "EnableDropSound", "PlayEffect", "MinimapIcon", "Continue",
    };

    public static bool IsAction(string word) => ActionWords.Contains(word);

    [GeneratedRegex(@"^(#?)\s*(Show|Hide|Minimal)\b(.*)$")] private static partial Regex Head();
    [GeneratedRegex(@"\$type->(\S+)")] private static partial Regex TypeTag();
    [GeneratedRegex(@"\$tier->(\S+)")] private static partial Regex TierTag();
    [GeneratedRegex(@"^(\w+)\s*(==|<=|>=|!=|=|<|>|!)?\s*(.*)$")] private static partial Regex Line();
    [GeneratedRegex("\"([^\"]*)\"|(\\S+)")] private static partial Regex Value();

    public static FilterFile Load(string path) => Parse(Path.GetFileName(path), File.ReadAllText(path));

    public static FilterFile Parse(string name, string text)
    {
        var newLine = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Split(newLine);
        var rules = new List<FilterRule>();
        FilterRule? rule = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var head = Head().Match(line);
            // A head behind "#" counts only when it is a switched-off rule: NeverSink's headers are comments with a space and prose ("# Show ...").
            if (head.Success && (head.Groups[1].Length == 0 || line.StartsWith("#Show", StringComparison.Ordinal) || line.StartsWith("#Hide", StringComparison.Ordinal)))
            {
                var rest = head.Groups[3].Value;
                rule = new FilterRule
                {
                    Index = rules.Count, FirstLine = i, LastLine = i, On = head.Groups[1].Length == 0, Hides = head.Groups[2].Value == "Hide",
                    Type = TypeTag().Match(rest) is { Success: true } t ? t.Groups[1].Value : "", Tier = TierTag().Match(rest) is { Success: true } r ? r.Groups[1].Value : "",
                };
                rules.Add(rule);
                continue;
            }
            if (rule == null) continue;
            var body = line;
            if (!rule.On)
            {
                // Inside a switched-off rule its lines stand behind "#"; a line without one is no part of it.
                if (!body.StartsWith('#')) { rule = null; continue; }
                body = body[1..];
            }
            // A remark at the end of a line ("ItemLevel >= 82 # ...") is not part of it; a "#" inside quotes is.
            body = WithoutRemark(body).Trim();
            if (body.Length == 0)
            {
                if (line.Trim().Length == 0) rule = null;   // the blank line after a rule ends it
                continue;
            }
            var m = Line().Match(body);
            if (!m.Success) continue;
            var word = m.Groups[1].Value;
            if (IsAction(word)) rule.Actions[word] = (m.Groups[2].Value + m.Groups[3].Value).Trim();
            else
                rule.Conditions.Add(new FilterCondition(word, m.Groups[2].Value,
                    Value().Matches(m.Groups[3].Value).Select(v => v.Groups[1].Success ? v.Groups[1].Value : v.Groups[2].Value).ToArray()));
            rule.LastLine = i;
        }
        return new FilterFile { Name = name, Lines = lines, NewLine = newLine, Rules = rules };
    }

    static string WithoutRemark(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == '#' && !quoted) return line[..i];
        }
        return line;
    }

    /// <summary>A value from the file's first lines ("VERSION" -&gt; "1.0.0b.2026.350.22", "TYPE" -&gt; "4-VERY STRICT"), or null.</summary>
    public string? Header(string key)
    {
        foreach (var line in Lines.Take(60))
        {
            var s = line.TrimStart('#', ' ');
            if (s.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase)) return s[(key.Length + 1)..].Trim();
        }
        return null;
    }

    /// <summary>The last rule carrying a type and a tier, switched off or not, with a look of its own; null when the filter has none.</summary>
    public FilterRule? Tagged(string type, string tier) => Rules.FirstOrDefault(r => r.Type == type && r.Tier == tier);
}
