using System.IO;
using System.Windows;
using System.Windows.Media;
using PoE2PriceTool.App.Agent;

namespace PoE2PriceTool.App;

/// <summary>
/// The Settings pop-up's Agent card (MainWindow.xaml, "5 the agent"): the talk and cancel keys (T74), Claude Code's path and sign-in (T73), and the two
/// models with their efforts (T69, T75). FillSettings fills it, Save checks and saves it with the others (MainWindow.xaml.cs), and the agent reads the
/// keys again (ApplySettings) - the models and efforts are read at each question.
/// Dillon 12-07 17:0x UTC: "Can we put some settings in the back end, like in the settings cog wheel about this? Just like letting you set like your Haiku
/// effort level and then setting your Opus effort level."
/// </summary>
public partial class MainWindow
{
    /// <summary>The effort choices (claude 2.1.325's --effort): "" first, shown as the model's own.</summary>
    static readonly string[] AgentEfforts = ["", "low", "medium", "high", "xhigh", "max"];

    static string EffortWords(string effort) => effort.Length == 0 ? "the model's own effort" : "effort " + effort;

    /// <summary>Each effort box's choices as filled (AgentEfforts, and a value settings.json holds that is not one of them, kept: F9b).</summary>
    List<string> _commandEfforts = [.. AgentEfforts], _searchEfforts = [.. AgentEfforts];

    /// <summary>The effort choices for a value: the list, with the value added at its end when it is not one of them (kept as it is, never saved as "").</summary>
    static List<string> EffortChoices(string value) =>
        AgentEfforts.Contains(value) ? [.. AgentEfforts] : [.. AgentEfforts, value];

    /// <summary>
    /// The Claude Code line being asked (claude auth status), or null. Round 17 fix pass, F1: Claude Code is asked only when the Settings pop-up opens
    /// (once per opening), when "Check again" is pressed, and after a failed question (ClaudeAgent) - never at the app's start, on Reload or on
    /// settings_set, which fill the card without asking; never two asks at once.
    /// </summary>
    Task? _claudeSignInAsking;

    /// <summary>The Settings pop-up opened (OpenSettings): the Claude Code line asked once, unless an ask is still running.</summary>
    void AskClaudeSignInOnOpen()
    {
        if (_claudeSignInAsking is { IsCompleted: false }) return;
        _claudeSignInAsking = ShowClaudeSignInAsync();
    }

    void FillAgentSettings()
    {
        var a = _e.Settings.Agent;
        AgentTalkKeyBox.Text = a.HotMicKey;
        AgentCancelKeyBox.Text = a.CancelKey;
        AgentClaudePathBox.Text = a.ClaudePath;
        foreach (var box in new[] { AgentCommandModelBox, AgentSearchModelBox })
            if (box.ItemsSource is null) box.ItemsSource = new[] { "haiku", "sonnet", "opus" };
        AgentCommandModelBox.Text = a.CommandModel;
        AgentSearchModelBox.Text = a.SearchModel;
        // F9b: an effort settings.json names that is not one of the choices is shown and saved back as it is ("effort ultra").
        // CLAUDE-CHOICE(effort-unknown-kept): such a value is one more choice in its box, at the end, for as long as it is set | IMPLIES: a level a later
        // Claude Code adds, typed in settings.json by hand, is never lost by a Save; choosing another level drops it from the box at the next opening.
        _commandEfforts = EffortChoices(a.CommandEffort.Trim());
        _searchEfforts = EffortChoices(a.SearchEffort.Trim());
        AgentCommandEffortBox.ItemsSource = _commandEfforts.Select(EffortWords).ToList();
        AgentSearchEffortBox.ItemsSource = _searchEfforts.Select(EffortWords).ToList();
        AgentCommandEffortBox.SelectedIndex = _commandEfforts.IndexOf(a.CommandEffort.Trim());
        AgentSearchEffortBox.SelectedIndex = _searchEfforts.IndexOf(a.SearchEffort.Trim());
        ShowAgentModelNotes();
    }

    /// <summary>
    /// Each model row's line: what a question there runs with, or - T75: "If a model refuses an effort level, the row says so" - the refusal Claude Code
    /// gave in this app run (ClaudeAgent.EffortRefused, CLAUDE-CHOICE(agent-effort-refused)).
    /// </summary>
    void ShowAgentModelNotes()
    {
        var a = _e.Settings.Agent;
        void Note(System.Windows.Controls.TextBlock line, string model, string effort, string what)
        {
            var refused = ClaudeAgent.EffortRefused.TryGetValue(model.Trim(), out var r) && r.Effort == effort.Trim() ? r.Message : null;
            line.Text = refused is not null ? $"{model}: {refused} - its questions run at the model's own effort until this is changed."
                : $"{what}: {(model.Trim().Length > 0 ? model.Trim() : "Claude Code's default model")}, {EffortWords(effort.Trim())}.";
            line.Foreground = (Brush)FindResource(refused is not null ? "VerdictEven" : "OnSurfaceMuted");
        }
        Note(AgentCommandNote, a.CommandModel, a.CommandEffort, "Small commands (pages, prices, the Compendium, settings)");
        Note(AgentSearchNote, a.SearchModel, a.SearchEffort, "Item searches made from what you describe, and which item to buy");
    }

    /// <summary>
    /// The Claude Code line under its path: found where, and signed in or not ("claude auth status" - no request to Claude). T73 (his 16:4x UTC: "when I
    /// give this to my friend, it's going to work. And then he can log in if he needs to").
    /// CLAUDE-CHOICE(agent-sign-in-row-check-runs): in Claude's check runs the line asks only a Claude Code at a path set in the box (the check's stand-in),
    /// never one found by itself | IMPLIES: a check never starts the claude installed on the PC.
    /// </summary>
    async Task ShowClaudeSignInAsync()
    {
        var path = AgentClaudePathBox.Text.Trim().Trim('"');
        void Say(string text, bool good)
        {
            AgentClaudeStatus.Text = text;
            var brush = (Brush)FindResource(good ? "Live" : "VerdictEven");
            AgentClaudeStatus.Foreground = brush;
            AgentClaudeDot.Fill = brush;
        }
        var claude = ClaudeAgent.FindClaude(path);
        if (claude is null)
        {
            Say(ClaudeAgent.NotFoundMessage(path), false);
            return;
        }
        if (TestMode && path.Length == 0)
        {
            Say($"Found at {claude} (a check run: its sign-in is not asked).", true);
            return;
        }
        Say($"Found at {claude} - asking its sign-in...", true);
        var s = await ClaudeAgent.SignInAsync(path);
        if (AgentClaudePathBox.Text.Trim().Trim('"') != path) return; // the box changed meanwhile: its own check says
        if (s.Error is not null) Say($"Found at {claude}, but its sign-in could not be read: {s.Error}", false);
        else if (!s.LoggedIn) Say($"Found at {claude}, not signed in: press Sign in (Claude Code's own sign-in opens), then Check again.", false);
        else Say($"Found at {claude}, signed in{(s.Method.Length > 0 ? $" ({s.Method}{(s.Plan.Length > 0 ? ", " + s.Plan : "")})" : "")}.", true);
    }

    void AgentCheckSignIn_Click(object sender, RoutedEventArgs args)
    {
        if (_claudeSignInAsking is { IsCompleted: false }) return;
        _claudeSignInAsking = ShowClaudeSignInAsync();
    }

    void AgentSignIn_Click(object sender, RoutedEventArgs args)
    {
        var path = AgentClaudePathBox.Text.Trim().Trim('"');
        if (TestMode)
        {
            SettingsNote.Text = "A check run: Claude Code's sign-in is not opened.";
            return;
        }
        SettingsNote.Text = ClaudeAgent.StartSignIn(path)
            ? "Claude Code's sign-in opened in a window of its own. When it is done, press Check again."
            : ClaudeAgent.NotFoundMessage(path);
    }

    /// <summary>Why the Agent card cannot be saved, or null: a key that does not read, the two keys the same, a Claude Code path with no file.</summary>
    string? AgentSettingsProblem()
    {
        var talk = HotMicKey.Parse(AgentTalkKeyBox.Text, out var talkProblem);
        if (talkProblem is not null) return "The talk key: " + talkProblem + ".";
        var cancel = HotMicKey.Parse(AgentCancelKeyBox.Text, out var cancelProblem);
        if (cancelProblem is not null) return "The cancel key: " + cancelProblem.Replace("the hot mic key", "the key", StringComparison.Ordinal) + ".";
        if (talk is not null && talk == cancel) return "The talk key and the cancel key must be different keys.";
        var path = AgentClaudePathBox.Text.Trim().Trim('"');
        if (path.Length > 0 && !File.Exists(path)) return $"Claude Code is not at {path}: fix the path, or empty it to find Claude Code by itself.";
        return null;
    }

    /// <summary>The Agent card into the settings (after AgentSettingsProblem said nothing); saved with the others by Save.</summary>
    void ReadAgentSettings()
    {
        var a = _e.Settings.Agent;
        a.HotMicKey = HotMicKey.Parse(AgentTalkKeyBox.Text, out _)?.ToString() ?? "";
        a.CancelKey = HotMicKey.Parse(AgentCancelKeyBox.Text, out _)?.ToString() ?? "";
        a.ClaudePath = AgentClaudePathBox.Text.Trim().Trim('"');
        a.CommandModel = AgentCommandModelBox.Text.Trim();
        a.SearchModel = AgentSearchModelBox.Text.Trim();
        a.CommandEffort = _commandEfforts[Math.Max(0, AgentCommandEffortBox.SelectedIndex)];
        a.SearchEffort = _searchEfforts[Math.Max(0, AgentSearchEffortBox.SelectedIndex)];
        // F3: a refusal is kept only while a row still has that model with that effort; a model or an effort changed clears it.
        foreach (var (model, refused) in ClaudeAgent.EffortRefused.ToList())
            if (!(model.Equals(a.CommandModel, StringComparison.OrdinalIgnoreCase) && refused.Effort == a.CommandEffort)
                && !(model.Equals(a.SearchModel, StringComparison.OrdinalIgnoreCase) && refused.Effort == a.SearchEffort))
                ClaudeAgent.EffortRefused.TryRemove(model, out _);
    }
}
