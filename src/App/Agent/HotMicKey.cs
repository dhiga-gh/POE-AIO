using System.Windows.Input;
using PoE2PriceTool.App.Game;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// The hot mic key (AgentSettings.HotMicKey): "F9", "Ctrl+F12", "Alt+Shift+M" - modifiers (Ctrl / Control, Alt, Shift, Win) joined by "+", then one key by
/// WPF's Key name. Dillon 12-06 17:50 UTC: "there's like a hot mic key sort of thing, and then you can map it to a key on your keyboard".
/// </summary>
public sealed record HotMicKey(ModifierKeys Modifiers, Key Key)
{
    /// <summary>The key as written in settings.json ("F9", "Ctrl+F12").</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(Key.ToString());
        return string.Join("+", parts);
    }

    /// <summary>The key a setting names, or null ("" = no hot mic key; a setting that does not read gives the reason).</summary>
    public static HotMicKey? Parse(string? text, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(text)) return null;
        var mods = ModifierKeys.None;
        Key? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= ModifierKeys.Control; continue;
                case "alt": mods |= ModifierKeys.Alt; continue;
                case "shift": mods |= ModifierKeys.Shift; continue;
                case "win" or "windows": mods |= ModifierKeys.Windows; continue;
            }
            if (key is not null || !Enum.TryParse<Key>(raw, ignoreCase: true, out var k) || k == Key.None
                || k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            {
                problem = $"the hot mic key \"{text}\" does not read (write it as F9 or Ctrl+F12: modifiers, then one key)";
                return null;
            }
            key = k;
        }
        if (key is null)
        {
            problem = $"the hot mic key \"{text}\" names no key";
            return null;
        }
        return new HotMicKey(mods, key.Value);
    }

    /// <summary>
    /// A key-down from the app's key hook is this key: the key itself, first press (not Windows' repeat), with exactly these modifiers held.
    /// CLAUDE-CHOICE(hot-mic-any-window): it counts whatever window is in front (his 17:59 UTC: "it needs to work even when I'm not selected on it") |
    /// IMPLIES: the same keys pressed in another program (a browser, an editor) also open the mic.
    /// </summary>
    public bool Matches(GameKeyEvent e) => !e.Repeat && e.Key == Key && e.Modifiers == Modifiers;
}
