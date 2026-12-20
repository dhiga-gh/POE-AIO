namespace PoE2PriceTool.Config;

/// <summary>
/// settings.json's "agent": the agent in the app (src/App/Agent). Dillon 12-06 17:33: "it'd be great to have an agent like in terminal in the app ... building
/// out like a hotkey. So even if you're not selected on the window, you can like press like, I don't know, F12 sort of thing or some key. And then the result
/// of it is that it opens the mic so you can talk to the agent."; 17:50 UTC (T21 (b)): "it doesn't have to be F12 ... there's like a hot mic key sort of thing,
/// and then you can map it to a key on your keyboard" / "You'd also need like hotkey settings and a default mic setting." / "we'd have to add like in
/// settings, like a Claude login sort of thing." A settings.json without "agent" reads these defaults. The Settings page's rows for them are the UI session's.
/// </summary>
public sealed class AgentSettings
{
    /// <summary>
    /// The hot mic key, as "F9", "Ctrl+F12", "Alt+Shift+M" (modifiers Ctrl, Alt, Shift, Win joined by "+", then one key by WPF's Key name). It works
    /// whatever window is in front, the game included (his 17:59 UTC: "it needs to work even when I'm not selected on it"). "" = no hot mic key (the agent is
    /// not listened for).
    /// Dillon 12-06 21:40 UTC: "Is F12 the best key for it? Like what's kind of a benign F key from like a desktop and Path of Exile perspective?"
    /// CLAUDE-CHOICE(hot-mic-default): "F9", one key with no modifier - VERIFIED 12-06 from his game's settings file: among the F keys his Path of Exile 2
    /// binds only F1 (the performance overlay) and F8 (screenshot); the price tool uses F3 (campaign mode) and Alt (the overlay); F12 alone is Steam's
    /// screenshot key (his game runs through Steam) and a browser's developer tools | IMPLIES: one press, nothing of the game's or Steam's on it; the key
    /// is kept to the app (hot-mic-key-kept, GameKeyboard), so no other program gets F9 while the agent is on. A settings.json with no "agent" value takes
    /// F9; a key he saved stays his.
    /// CLAUDE-CHOICE(agent-on-by-default): the agent is on from the first start (the key set to F9) | IMPLIES: every start of the app puts the
    /// shared key hook in and the game's elevation watch on (as the Alt overlay does when it is on), and the 466 MB speech model is fetched on the first
    /// press; clearing the key turns all of it off.
    /// CLAUDE-CHOICE(hot-mic-empty-off): "" switches the hot mic off | IMPLIES: there is no separate on/off switch; clearing the key in Settings turns it off.
    /// </summary>
    public string HotMicKey { get; set; } = "F9";

    /// <summary>The mic, by its name as Windows lists it (AgentMic.Devices); "" = Windows' default recording device.</summary>
    public string MicDevice { get; set; } = "";

    /// <summary>Whisper's model, run on this PC (his T21 (b)): "small.en" (ggml-small.en.bin, about 466 MB, fetched once into the data folder on the
    /// mic's first use). Only the approved model is known to the app.</summary>
    public string WhisperModel { get; set; } = "small.en";

    /// <summary>The claude command (Claude Code, run on his own plan - his T20 (a)); "" = found by itself (%USERPROFILE%\.local\bin, then PATH).</summary>
    public string ClaudePath { get; set; } = "";

    /// <summary>Before T69: the one model Claude Code used ("" = Claude Code's own default). Read for nothing since T69 - CommandModel and SearchModel
    /// replace it; kept so a settings.json that names it still loads as before.</summary>
    public string ClaudeModel { get; set; } = "";

    /// <summary>
    /// T69, Dillon 12-07 16:4x UTC: "a lot of this should be done in Haiku. And a lot of this should be done in like, I mean, only really like the item
    /// search could probably needed to be done in Opus because that takes a bit of like understanding, but the rest of them were like more small
    /// commands." The model every question goes to first (Claude Code's --model: "haiku", "sonnet", "opus" or a full model name); "" = Claude Code's
    /// own default. A settings.json from before T69 has no "commandModel" and reads "haiku".
    /// </summary>
    public string CommandModel { get; set; } = "haiku";

    /// <summary>The model an item search made from his description is handed to (T69): the app asks the same question again with it. "" = Claude
    /// Code's own default. A settings.json from before T69 reads "opus".</summary>
    public string SearchModel { get; set; } = "opus";

    /// <summary>T75, Dillon 12-07 17:0x UTC: "I'd like to try out Haiku low." / "letting you set like your Haiku effort level and then setting your Opus
    /// effort level." The commands model's effort, sent as "--effort &lt;level&gt;" (low, medium, high, xhigh, max); "" = the model's own.</summary>
    public string CommandEffort { get; set; } = "low";

    /// <summary>The item-search model's effort (T75). CLAUDE-CHOICE(agent-opus-effort-medium): medium - he approved it 12-07 17:1x UTC ("I approve your
    /// default") | IMPLIES: an item search thinks less than at Opus's own default; he can raise it in Settings.</summary>
    public string SearchEffort { get; set; } = "medium";

    /// <summary>
    /// T74, Dillon 12-07 17:1x UTC: "just a different F key to cancel ... we need to click like benign F keys though." / "if like you can read a control
    /// F9, that'd be fine too." The key that cancels the question being read or answered, written as HotMicKey is.
    /// CLAUDE-CHOICE(agent-cancel-ctrl-f9): "Ctrl+F9" - of his two, the one known to be benign (F9 is his talk key, which no program of his binds) |
    /// IMPLIES: F9 with Ctrl held cancels and never talks, starts or stops; F9 alone keeps its "still working" answer while a question runs. "" = no
    /// cancel key (the panel's Cancel button still cancels).
    /// </summary>
    public string CancelKey { get; set; } = "Ctrl+F9";
}
